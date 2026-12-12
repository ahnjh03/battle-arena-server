using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace BattleArenaServer
{
    /// <summary>맵에 떨어져 있는 아이템 하나</summary>
    public class Item
    {
        public int Id;
        public int X;
        public int Y;

        /// <summary>
        /// 아이템 종류 — ItemKind 와 같은 번호 (클라이언트 enum ItemType 과도 같음)
        ///
        ///   0 코인 1점 · 1 보석 5점 · 2 자석 (1회성 아이템, 바로 점수 없음)
        /// </summary>
        public int Type;

        /// <summary>기말 2단계 : 점수는 MySQL item_types.score_value 에서 (GameData)</summary>
        public int Points => GameData.ScoreOf(Type);
    }

    /// <summary>
    /// ═══════════════════════════════════════════════
    ///  게임 루프 — 6주차 틱 루프 + 기말 "방"
    ///
    ///  ── 틱 하나에서 일어나는 일 ──
    ///
    ///      0. 할 일    ClientSession 이 맡긴 방 명령 처리 (매칭 · 초대 코드 · 아이템 사용 …)
    ///      1. 방       카운트다운 → 판 시작 → 60초 → 결과 → 한 판 더 / 닫기
    ///      2. 받기     쌓인 MOVE 를 검사해서 사람별 줄에 세움
    ///      3. 걸음     각 줄에서 "딱 하나" 꺼내 좌표를 계산 (Shift 달리기 반영)
    ///      4. 게임     방마다 아이템 스폰 · 획득 판정 · 1회성 아이템 5초 판정
    ///      5. 알리기   방마다 STATE · ITEMS 를 그 방 사람에게만
    ///
    ///  ★ 이 루프는 한 번에 하나만 돕니다. 그래서 lock 이 하나도 없습니다.
    ///    방 명령도 ClientSession 에서 바로 처리하지 않고 Post 로 맡겨서
    ///    이 루프 안에서 처리합니다. "두 명이 동시에 같은 방에 들어오면?" 이 생기지 않습니다.
    ///
    ///  방 관리 · 판 진행 · 아이템은 GameLoop.Rooms.cs 에 있습니다.
    /// ═══════════════════════════════════════════════
    /// </summary>
    public partial class GameLoop
    {
        // ── 맵 ──
        public const int MAP_W = 20;
        public const int MAP_H = 12;

        /// <summary>틱 간격 (33ms ≒ 초당 30번)</summary>
        private const int TICK_MS = 33;

        /// <summary>초 → 틱</summary>
        private static int Ticks(double seconds) => (int)Math.Round(seconds * 1000 / TICK_MS);

        // ═══════════════════════════════════════
        // 기말 : 달리기 (Shift)
        //
        //   걷기   4틱(132ms)마다 한 칸
        //   달리기 2틱( 66ms)마다 한 칸 — 한 걸음에 스태미나 5
        //   스태미나 최대 150 → 30걸음(약 2초) 달리면 바닥. 멈추고 0.5초 뒤부터 다시 참 (약 5초면 가득)
        //
        //   클라이언트는 MOVE 끝에 "Shift 눌렀음(1)" 만 보냅니다.
        //   달릴 수 있는지(스태미나가 남았는지)는 서버가 정합니다. → 스태미나 핵이 안 통함
        // ═══════════════════════════════════════
        public const int STAMINA_MAX    = 150;
        public const int RUN_COST       = 5;
        public const int RUN_STEP_TICKS = 2;

        /// <summary>
        /// 한 사람 줄에 쌓아둘 수 있는 입력 개수 (오늘의 핵심 상수 ①)
        ///
        /// ★ 이 상수는 속도핵을 막는 장치가 아닙니다.
        ///   속도는 STEP_TICKS(걸음 쿨타임)가 막습니다.
        ///   줄에 300개가 쌓여 있어도 132ms 에 한 칸 이상은 못 갑니다.
        ///
        /// 이 상수가 막는 것은 "밀린 입력이 한참 동안 재생되는 것" 입니다.
        ///
        ///   상한이 없으면
        ///     · 치터가 0.04초에 300개를 보내고 손을 떼도
        ///       캐릭터가 300 x 132ms = 약 40초 동안 혼자 걸어갑니다
        ///     · 그 사이 새로 누른 키는 300개 뒤에 줄을 서서
        ///       40초 뒤에야 반영됩니다
        ///     · 네트워크가 3초 끊겼던 정상 사용자도
        ///       3초 전 입력을 다 재생하느라 조작이 3초 밀립니다
        ///     · 줄이 끝없이 길어져 서버 메모리를 먹습니다
        ///
        ///   상한이 5면 밀려 봐야 0.66초 분량이고,
        ///   옛것부터 버리니 금방 최신 입력으로 돌아옵니다.
        ///
        /// 왜 0 이 아니라 5 인가 — 네트워크는 고르지 않습니다.
        /// 132ms 간격으로 보내도 가끔 두 개가 붙어서 옵니다.
        /// 조금 쌓아둬야 그 울렁임을 흡수해서 안 끊깁니다.
        /// </summary>
        private const int MAX_PENDING = 5;

        /// <summary>
        /// 한 걸음에 필요한 틱 수 (오늘의 핵심 상수 ②)
        ///
        /// 틱당 하나씩 꺼내 쓰기만 하면 최고 속도가 초당 30칸이 됩니다.
        /// 클라이언트는 0.132초마다 한 번 보내니 초당 7~8칸인데,
        /// 치터는 초당 30칸까지 낼 수 있다는 뜻입니다. 여전히 4배 빠릅니다.
        ///
        /// 그래서 걸음에도 쿨타임을 둡니다.
        /// 4틱 = 132ms = 클라이언트의 이동 쿨다운과 같은 값입니다.
        ///
        /// ★ 이 값과 GameConfig.MOVE_COOLDOWN 은 같아야 합니다.
        ///   서버가 더 느리면 입력이 쌓여서 조작이 밀리고,
        ///   서버가 더 빠르면 치터에게 여유를 주는 셈입니다.
        /// </summary>
        private const int STEP_TICKS = 4;

        /// <summary>
        /// ═══════════════════════════════════════════════
        ///  교수님 시연용 스위치 (학생 자료에는 없습니다)
        ///
        ///  true 로 켜면 두 가지가 꺼집니다.
        ///      · 걸음 쿨타임       (STEP_TICKS)    ← 속도핵을 막던 것
        ///      · 입력 버퍼 상한   (MAX_PENDING)   ← 밀린 입력을 버리던 것
        ///
        ///  1교시에 "이제 다 막혔겠죠?" 하고 예제 G 6번을 돌려
        ///  뚫리는 걸 보여줄 때 씁니다.
        ///
        ///  ★ 소스를 주석 처리하지 마세요.
        ///    실행할 때 --nodefense 를 붙이면 됩니다.
        ///
        ///      BattleArenaServer.exe --nodefense
        ///
        ///    Visual Studio 에서는
        ///      프로젝트 속성 → 디버그 → 명령줄 인수 에 --nodefense
        /// ═══════════════════════════════════════════════
        /// </summary>
        public static bool DefenseOff = false;

        private readonly UdpServer _udp;
        private readonly Random _rng = new Random();
        private readonly SaveQueue _saveQueue;

        /// <summary>
        /// 사람별 입력 줄
        ///
        /// UdpServer 의 큐는 전원이 섞인 한 줄입니다.
        /// 사람별로 나눠야 한 명당 하나씩 꺼내 쓸 수 있습니다.
        /// </summary>
        private readonly Dictionary<int, Queue<InputCommand>> _pending
            = new Dictionary<int, Queue<InputCommand>>();

        /// <summary>
        /// [기말] 틱 루프에 맡겨진 할 일
        ///
        /// ClientSession(사람마다 따로 도는 수신 루프)이 방을 직접 바꾸면
        /// 여러 쓰레드가 같은 방을 동시에 건드리게 됩니다.
        /// 그래서 "할 일" 만 넣어 두고, 틱 루프가 꺼내서 처리합니다.
        /// 6주차에 UdpServer → Inputs 큐 → GameLoop 로 나눈 것과 같은 모양입니다.
        /// </summary>
        private readonly ConcurrentQueue<Action> _commands = new ConcurrentQueue<Action>();

        public void Post(Action command) => _commands.Enqueue(command);

        private long _tick;
        private long _inputCount;
        private long _rejectCount;
        private long _dropCount;

        public long Tick        => _tick;
        public long InputCount  => _inputCount;
        public long RejectCount => _rejectCount;
        public long DropCount   => _dropCount;

        public GameLoop(UdpServer udp, SaveQueue saveQueue)
        {
            _udp       = udp;
            _saveQueue = saveQueue;
        }

        // ═══════════════════════════════════════
        // 루프
        // ═══════════════════════════════════════
        public async Task RunAsync()
        {
            Console.WriteLine($"[게임] 틱 루프 시작 ({1000 / TICK_MS}fps · 맵 {MAP_W}x{MAP_H})");
            Console.WriteLine($"[게임] 입력 버퍼 {MAX_PENDING}개 · " +
                              $"걸음 {STEP_TICKS}틱({STEP_TICKS * TICK_MS}ms) · 달리기 {RUN_STEP_TICKS}틱({RUN_STEP_TICKS * TICK_MS}ms)");
            Console.WriteLine($"[게임] 방 {Room.MAX_MEMBERS}명 · 한 판 {RoundSeconds}초 · 한 판 더 대기 {REMATCH_SECONDS}초");
            Console.WriteLine($"[게임] 기말 빌드 — 스태미나 {STAMINA_MAX}(달리면 한 걸음 -{RUN_COST}) · 자석(E) {MAGNET_SPAWN_SECONDS}초마다 등장");
            Console.WriteLine();

            // 서버가 꺼질 때 남은 방 기록은 의미가 없으니 지우고 시작합니다
            await RoomCache.ClearAsync();

            // ── 기말 : 틱 시계를 Stopwatch 로 맞춥니다 ──
            //   Task.Delay(33) 만 쓰면 Windows 타이머(약 15.6ms 단위) 때문에
            //   실제 한 틱이 46ms 쯤으로 늘어납니다. 그러면 서버 걸음이 클라이언트 예측(132ms)보다
            //   느려져서 입력이 밀리고, 보정할 때 캐릭터가 뒤로 당겨져 버벅여 보였습니다.
            //   "다음 틱 예정 시각" 을 정해 두고 남은 시간만 기다리면 평균이 정확히 33ms 가 됩니다.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            long nextTickMs = TICK_MS;

            while (true)
            {
                long waitMs = nextTickMs - clock.ElapsedMilliseconds;
                if (waitMs > 0) await Task.Delay((int)waitMs);

                // 너무 많이 밀렸으면(서버가 잠깐 멈춘 경우) 따라잡지 말고 지금부터 다시 셉니다
                if (clock.ElapsedMilliseconds - nextTickMs > TICK_MS * 5)
                    nextTickMs = clock.ElapsedMilliseconds;
                nextTickMs += TICK_MS;

                _tick++;

                var sessions = GameServer.Instance.GetSessions();

                // 0. 맡겨진 방 명령
                RunCommands();

                // 1. 방 진행 (카운트다운 · 판 끝 · 결과 화면 끝)
                UpdateRooms();

                // 2. 받은 입력을 검사해서 사람별 줄에 세운다
                IntakeInputs();

                // 3. 각 줄에서 하나씩 꺼내 걸음을 옮긴다
                StepPlayers(sessions);

                // 4. 게임 로직 — 판이 진행 중인 방만
                foreach (Room room in _rooms.Values)
                {
                    if (room.State != RoomState.Playing) continue;

                    if (_tick % SPAWN_TICKS == 0) SpawnItem(room);
                    if (_tick >= room.NextMagnetTick)
                    {
                        SpawnMagnet(room);
                        room.NextMagnetTick = _tick + MAGNET_SPAWN_TICKS;
                    }
                    CheckPickups(room);
                    CheckHeldItems(room);
                }

                // 5. 알리기 — 방마다 그 방 사람에게만
                foreach (Room room in _rooms.Values)
                    await BroadcastAsync(room);
            }
        }

        private void RunCommands()
        {
            while (_commands.TryDequeue(out Action? command))
            {
                try
                {
                    command();
                }
                catch (Exception ex)
                {
                    // 명령 하나가 터져도 틱 루프는 계속 돌아야 합니다
                    Console.WriteLine($"[게임] 명령 처리 중 에러 : {ex.Message}");
                }
            }
        }

        // ═══════════════════════════════════════
        // 2. 받기 — 검사해서 줄에 세우기만 합니다
        //
        //    여기서는 "움직이지" 않습니다.
        //    움직이는 것은 StepPlayers 가 합니다.
        // ═══════════════════════════════════════
        private void IntakeInputs()
        {
            while (_udp.Inputs.TryDequeue(out InputCommand cmd))
            {
                _inputCount++;

                // ── 검사 1 : 로그인한 사람인가 ──
                ClientSession? s = GameServer.Instance.FindSession(cmd.PlayerId);
                if (s == null)
                {
                    _rejectCount++;
                    continue;
                }

                // ── 검사 2 : 정말 그 사람이 보낸 건가 ──
                //   패킷에 적힌 PlayerId 를 그대로 믿으면
                //   누구든 남의 ID 를 적어 보낼 수 있습니다.
                if (s.UdpEndPoint == null)
                {
                    s.UdpEndPoint = cmd.From;
                    Console.WriteLine($"[UDP] {s.Nickname} 주소 등록 : {cmd.From}");
                }
                else if (!Equals(s.UdpEndPoint, cmd.From))
                {
                    _rejectCount++;
                    continue;
                }

                // ── 검사 3 : 지난 번호인가 ──
                //   UDP 는 순서를 보장하지 않습니다.
                //   늦게 도착한 옛날 패킷은 버립니다.
                if (cmd.Seq <= s.LastSeq)
                {
                    _rejectCount++;
                    continue;
                }
                s.LastSeq = cmd.Seq;

                // ── 검사 4 : 한 걸음 거리인가 ──
                if (Math.Abs(cmd.Dx) > 1 || Math.Abs(cmd.Dy) > 1)
                {
                    _rejectCount++;
                    continue;
                }

                // ── 통과 : 줄에 세운다 ──
                if (!_pending.TryGetValue(cmd.PlayerId, out Queue<InputCommand>? q))
                {
                    q = new Queue<InputCommand>();
                    _pending[cmd.PlayerId] = q;
                }

                // ★ 줄이 꽉 찼으면 "가장 오래된 것" 을 버립니다
                //
                //   정상 클라이언트는 여기 걸리지 않습니다.
                //   0.132초마다 한 번 보내고 서버도 그 속도로 꺼내니
                //   줄 길이가 0~1 사이에서 움직입니다.
                //
                //   걸리는 건 치터, 또는 네트워크가 끊겼다 돌아와서
                //   밀린 입력이 한꺼번에 도착한 경우입니다.
                //
                //   ── 왜 새것이 아니라 옛것을 버리나 ──
                //
                //   새것을 버리면 서버는 옛 입력(1~5번)만 처리하고
                //   AckSeq 가 5 에서 멈춥니다. 클라는 버려진 6~12번을
                //   "아직 확인 안 됨" 으로 계속 들고 있어서
                //   서버 위치 + 7칸에 머뭅니다. 서버와 영영 어긋납니다.
                //
                //   옛것을 버리면 남는 건 8~12번이고, 첫 처리에서
                //   AckSeq 가 8 이 됩니다. 클라는 1~8번을 한꺼번에 지우고
                //   바로 서버 위치로 맞춰집니다.
                //
                //   입력은 "그 순간의 의도" 라서 최신 것이 더 중요합니다.
                //
                //   속도핵을 쓰면 여기서 폐기 숫자가 크게 오릅니다.
                //   (속도를 막는 건 StepPlayers 의 걸음 쿨타임이고,
                //    여기는 그 흔적이 숫자로 남는 곳입니다)
                if (!DefenseOff && q.Count >= MAX_PENDING)
                {
                    q.Dequeue();          // 가장 오래된 것을 버리고
                    _dropCount++;
                }

                q.Enqueue(cmd);           // 방금 온 것은 넣는다
            }
        }

        // ═══════════════════════════════════════
        // 3. 걸음 — 서버가 시계를 갖는 지점
        //
        //    조건 두 개를 모두 만족해야 한 걸음입니다.
        //
        //      (1) 걸음 쿨타임이 끝났나   STEP_TICKS 마다 한 번
        //      (2) 줄에 입력이 있나        없으면 가만히 있는다
        //
        //    줄에 5개가 쌓여 있어도 쿨타임이 안 끝났으면 안 움직입니다.
        //    남은 것은 다음 차례로 넘어갑니다.
        //
        //    → 패킷을 아무리 빨리 보내도 속도가 안 빨라집니다
        // ═══════════════════════════════════════
        private void StepPlayers(List<ClientSession> sessions)
        {
            foreach (var s in sessions)
            {
                // 스태미나는 달리기를 멈추고 0.5초(15틱) 뒤부터 매 틱 1씩 찹니다
                if (s.Stamina < STAMINA_MAX && _tick - s.LastRunTick > 15) s.Stamina++;

                if (!_pending.TryGetValue(s.PlayerId, out Queue<InputCommand>? q)) continue;
                if (q.Count == 0) continue;

                // ── 기말 : 방 밖(로비)이면 입력을 버립니다 ──
                //   그냥 두면 줄에 쌓였다가 방에 들어가는 순간 한꺼번에 재생됩니다.
                //   버리면서 AckSeq 는 올려 줘야 클라이언트 예측이 서버 자리로 돌아옵니다.
                if (s.Room == null)
                {
                    while (q.Count > 0) s.AckSeq = q.Dequeue().Seq;
                    continue;
                }

                // (1) 아직 걸음 차례가 아니면 넘어갑니다
                if (!DefenseOff && _tick < s.NextStepTick) continue;

                InputCommand cmd = q.Dequeue();

                // ── 기말 : 걸음 간격 — 걷기 4틱 · 달리기 2틱 ──
                //   Shift 를 눌렀어도 스태미나가 모자라면 걷습니다. 판단은 서버가 합니다.
                bool running = cmd.Run && s.Stamina >= RUN_COST && (cmd.Dx != 0 || cmd.Dy != 0);
                if (running)
                {
                    s.Stamina    -= RUN_COST;
                    s.LastRunTick = _tick;
                }

                s.NextStepTick = _tick + (running ? RUN_STEP_TICKS : STEP_TICKS);

                // 좌표는 서버가 계산합니다
                s.X = Math.Clamp(s.X + cmd.Dx, 0, MAP_W - 1);
                s.Y = Math.Clamp(s.Y + cmd.Dy, 0, MAP_H - 1);

                // ★ 어디까지 반영했는지 적어둡니다 (STATE 의 AckSeq)
                s.AckSeq = cmd.Seq;
            }

            // 나간 사람의 줄 치우기
            if (_pending.Count > sessions.Count)
            {
                var live = new HashSet<int>();
                foreach (var s in sessions) live.Add(s.PlayerId);

                var gone = new List<int>();
                foreach (int id in _pending.Keys)
                    if (!live.Contains(id)) gone.Add(id);

                foreach (int id in gone) _pending.Remove(id);
            }
        }
    }
}
