using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace BattleArenaServer
{
    /// <summary>
    /// ═══════════════════════════════════════════════
    ///  [기말] 방 · 판 · 아이템
    ///
    ///  배틀 아레나 기획(README)을 서버 코드로 옮긴 부분입니다.
    ///
    ///    게임을 켰다          로그인 → 로비 → 빠른 매칭 / 사설 방
    ///    친구랑 같이 하고 싶다 방 만들기 → 초대 코드 → 친구가 코드로 참가
    ///    캐릭터를 움직였다     8방향 · Shift 달리기 · E 자석(1회성 아이템)
    ///    아이템을 먹었다       1회성 아이템은 5초 — 쓰면 점수 -2, 안 쓰면 +3
    ///    게임이 끝났다         결과 화면 → 한 판 더(둘 다) / 나가기
    ///
    ///  여기 있는 함수는 전부 틱 루프 안에서만 불립니다.
    ///  (ClientSession 은 Post 로 맡기기만 합니다)
    /// ═══════════════════════════════════════════════
    /// </summary>
    public partial class GameLoop
    {
        // ── 판 ──

        /// <summary>한 판 길이 (초) — 기획 60초. --round 15 처럼 바꿀 수 있습니다 (시연용)</summary>
        public static int RoundSeconds = 60;

        /// <summary>두 명이 모이고 판이 시작되기까지</summary>
        public const int COUNTDOWN_SECONDS = 3;

        /// <summary>결과 화면에서 "한 판 더" 를 기다리는 시간 — 지나면 방을 닫고 둘 다 로비로</summary>
        public const int REMATCH_SECONDS = 15;

        // ── 아이템 ──

        /// <summary>몇 틱마다 아이템을 하나 뿌릴지 (45틱 ≒ 1.5초)</summary>
        private const int SPAWN_TICKS = 45;

        /// <summary>맵에 동시에 존재할 수 있는 아이템 수</summary>
        private const int MAX_ITEMS = 8;

        /// <summary>아이템을 주울 수 있는 거리 — 자석 중이면 주위 MAGNET_RANGE 칸 안의 아이템을 전부</summary>
        private const int PICK_RANGE   = 1;
        private const int MAGNET_RANGE = 2;

        /// <summary>보석이 나올 확률 (%) — 나머지는 코인</summary>
        private const int GEM_PERCENT     = 20;

        /// <summary>자석은 확률이 아니라 10초마다 하나씩 (네모 모양 · E)</summary>
        public const int MAGNET_SPAWN_SECONDS = 10;
        private static readonly int MAGNET_SPAWN_TICKS = Ticks(MAGNET_SPAWN_SECONDS);

        // ── 1회성 아이템 규칙 ──
        private static readonly int HOLD_TICKS   = Ticks(5);    // 들고 있을 수 있는 시간
        private const int           HOLD_BONUS   = 3;           // 안 쓰고 버티면 +3
        private const int           USE_COST     = 2;           // 쓰면 -2
        // 자석 시간은 MySQL item_types.duration_sec (기본 3초) — GameData

        // ── 방 목록 (틱 루프만 건드림 → 일반 Dictionary) ──
        private readonly Dictionary<int, Room>    _rooms  = new Dictionary<int, Room>();
        private readonly Dictionary<string, Room> _byCode = new Dictionary<string, Room>();
        private int _nextRoomId;
        private int _nextItemId;

        // ── 통계 (GameServer 가 2초마다 출력) ──
        public int ItemCount   => _rooms.Values.Sum(r => r.Items.Count);
        public string RoomSummary
        {
            get
            {
                int playing = 0, waiting = 0;
                foreach (var r in _rooms.Values)
                {
                    if (r.State == RoomState.Playing) playing++;
                    else if (r.State == RoomState.Waiting) waiting++;
                }
                return $"방 {_rooms.Count,2} (진행 {playing} · 대기 {waiting})";
            }
        }

        // ═══════════════════════════════════════
        // 방 명령 — ClientSession 이 Post 로 맡긴 것들
        // ═══════════════════════════════════════

        /// <summary>빠른 매칭 — 상대를 기다리는 빠른 매칭 방이 있으면 거기로, 없으면 새로</summary>
        public void QuickMatch(ClientSession s)
        {
            if (!s.IsConnected) return;

            if (s.Room != null)
            {
                if (!s.Room.IsPrivate && s.Room.State == RoomState.Waiting) return;   // 이미 기다리는 중
                LeaveRoom(s, "빠른 매칭");
            }

            Room? room = _rooms.Values.FirstOrDefault(
                r => !r.IsPrivate && r.State == RoomState.Waiting && !r.IsFull);

            room ??= NewRoom(isPrivate: false);
            Join(s, room);
        }

        /// <summary>사설 방 만들기 — 초대 코드를 받아 친구에게 알려 줍니다</summary>
        public void CreatePrivateRoom(ClientSession s)
        {
            if (!s.IsConnected) return;
            if (s.Room != null) LeaveRoom(s, "방 만들기");

            Join(s, NewRoom(isPrivate: true));
        }

        /// <summary>
        /// 초대 코드로 들어가기
        ///
        /// roomId 는 ClientSession 이 Redis(invite:코드)에서 찾아 온 값입니다.
        /// Redis 가 꺼져 있으면 null 이고, 그때는 메모리에서 찾습니다.
        /// </summary>
        public void JoinByCode(ClientSession s, string code, int? roomId)
        {
            if (!s.IsConnected) return;

            Room? room = null;
            string from = "메모리";

            if (roomId.HasValue && _rooms.TryGetValue(roomId.Value, out Room? r1) && r1.Code == code)
            {
                room = r1;
                from = "Redis";
            }
            else if (_byCode.TryGetValue(code, out Room? r2))
            {
                room = r2;
            }

            if (room == null)
            {
                SendLobby(s, $"초대 코드 {code} 방을 찾을 수 없습니다.");
                return;
            }
            if (room == s.Room) return;
            if (room.IsFull)
            {
                SendLobby(s, $"{code} 방은 이미 꽉 찼습니다.");
                return;
            }

            Console.WriteLine($"[방] 초대 코드 {code} → {room} ({from}에서 찾음)");

            if (s.Room != null) LeaveRoom(s, "다른 방으로");
            Join(s, room);
        }

        /// <summary>결과 화면에서 한 판 더(want=true) / 나가기(false)</summary>
        public void Rematch(ClientSession s, bool want)
        {
            Room? room = s.Room;
            if (room == null || room.State != RoomState.Result) return;

            if (!want)
            {
                LeaveRoom(s, "나가기");
                return;
            }

            s.WantsRematch = true;

            // 기말 2단계 : 방금 끝난 판의 match_results.wants_rematch = 1 (저장이 끝나면 UPDATE)
            if (room.LastRecord != null && s.DbPlayerId != 0)
                _ = MatchRepository.MarkRematchAsync(room.LastRecord, s.DbPlayerId, s.Nickname);

            // 상대가 이미 나갔으면 이 방에서 새 상대를 기다립니다
            if (!room.IsFull)
            {
                room.State = RoomState.Waiting;
                s.ResetForRound();
                room.Broadcast(room.Info(WaitingMessage(room)));
                RoomCache.Save(room);
                return;
            }

            // ★ 둘 다 "한 판 더" 여야 같은 방에서 새 판 (ERD : match_results.wants_rematch)
            if (room.Members.All(m => m.WantsRematch))
            {
                Console.WriteLine($"[방] {room} 한 판 더!");
                StartCountdown(room, "둘 다 한 판 더! 곧 시작합니다");
            }
            else
            {
                room.Broadcast(room.Info($"{s.Nickname}님이 한 판 더를 원합니다"));
            }
        }

        /// <summary>
        /// 방에서 나가기 — 나가기 버튼 · 결과 화면 N · 접속 끊김 모두 여기로 옵니다
        /// </summary>
        public void LeaveRoom(ClientSession s, string reason)
        {
            Room? room = s.Room;
            if (room == null) return;

            // 판 도중에 나가면 그 판은 여기서 끝냅니다 (나간 사람 점수도 기록에 남김)
            if (room.State == RoomState.Playing)
                EndRound(room, $"{s.Nickname}님이 나가서 판이 끝났습니다");

            room.Members.Remove(s);
            s.Room = null;
            s.Held.Clear();

            Console.WriteLine($"[방] {s.Nickname} ← {room} 나감 ({reason}) · 남은 {room.Members.Count}명");

            if (s.IsConnected) SendLobby(s, "로비로 돌아왔습니다.");

            if (room.IsEmpty)
            {
                CloseRoom(room, "");
                return;
            }

            switch (room.State)
            {
                case RoomState.Countdown:
                    room.State = RoomState.Waiting;
                    room.Broadcast(room.Info($"{s.Nickname}님이 나갔습니다. " + WaitingMessage(room)));
                    break;

                case RoomState.Waiting:
                    room.Broadcast(room.Info(WaitingMessage(room)));
                    break;

                case RoomState.Result:
                    room.Broadcast(room.Info($"{s.Nickname}님이 나갔습니다. Y 를 누르면 새 상대를 기다립니다"));
                    break;
            }

            RoomCache.Save(room);
        }

        /// <summary>
        /// 1회성 아이템 쓰기 (E 자석)
        ///
        /// 들고 있는지 · 판 중인지 · 5초가 안 지났는지 전부 서버가 확인합니다.
        /// 클라이언트가 "썼다" 고 보내도 안 들고 있으면 아무 일도 없습니다.
        /// </summary>
        public void UseItem(ClientSession s, int kind)
        {
            Room? room = s.Room;
            if (room == null || room.State != RoomState.Playing) return;
            if (!ItemKind.IsSpecial(kind)) return;
            if (!s.Held.Remove(kind)) return;          // 안 들고 있음

            s.Score = Math.Max(0, s.Score - USE_COST);
            s.Used++;

            // 자석 : 3초 동안 주위 2칸 안의 아이템을 전부 먹습니다 (CheckPickups)
            //   시간은 DB item_types.duration_sec 에서 읽은 값
            double duration = GameData.DurationOf(kind);
            int    seconds  = (int)Math.Round(duration);
            s.MagnetUntilTick = _tick + Ticks(duration);

            Console.WriteLine($"[아이템] {room} {s.Nickname} {ItemKind.Korean(kind)} 사용 ({seconds}초) · 점수 -{USE_COST}");

            _ = s.SendAsync(new HoldPacket { Kind = kind, Action = "use", Points = -USE_COST });

            room.Broadcast(new EffectPacket
            {
                PlayerId = s.PlayerId,
                Nickname = s.Nickname,
                Kind     = kind,
                Seconds  = seconds,
            });

            double t = RoundTime(room);
            room.Events.Add(new RoundEvent
            {
                T = t, Type = "use", Who = s.Nickname, Item = ItemKind.Code(kind), Points = -USE_COST,
            });
            UpdateLeader(room, t);
            BroadcastScore(room);
        }

        // ═══════════════════════════════════════
        // 방 만들기 · 들어가기 · 닫기
        // ═══════════════════════════════════════
        private Room NewRoom(bool isPrivate)
        {
            int id = ++_nextRoomId;
            string code = isPrivate ? NewInviteCode() : "";

            var room = new Room(id, isPrivate, code);
            _rooms[id] = room;
            if (code.Length > 0) _byCode[code] = room;

            Console.WriteLine($"[방] {room} 만듦 ({(isPrivate ? "사설" : "빠른 매칭")})");
            return room;
        }

        /// <summary>헷갈리는 글자(0 O 1 I)를 뺀 4글자 코드</summary>
        private string NewInviteCode()
        {
            const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            while (true)
            {
                var sb = new StringBuilder(4);
                for (int i = 0; i < 4; i++) sb.Append(chars[_rng.Next(chars.Length)]);
                string code = sb.ToString();
                if (!_byCode.ContainsKey(code)) return code;
            }
        }

        private void Join(ClientSession s, Room room)
        {
            room.Members.Add(s);
            s.Room = room;
            s.ResetForRound();

            Console.WriteLine($"[방] {s.Nickname} → {room} ({room.Members.Count}/{Room.MAX_MEMBERS})");

            if (room.IsFull) StartCountdown(room, $"{room.MemberNames} — 곧 시작합니다");
            else             room.Broadcast(room.Info(WaitingMessage(room)));

            RoomCache.Save(room);
        }

        private static string WaitingMessage(Room room)
            => room.IsPrivate
                ? $"초대 코드 {room.Code} 를 친구에게 알려 주세요. 기다리는 중..."
                : "상대를 찾는 중...";

        private void CloseRoom(Room room, string message)
        {
            foreach (var m in room.Members)
            {
                m.Room = null;
                m.Held.Clear();
                if (m.IsConnected) SendLobby(m, message);
            }
            room.Members.Clear();

            _rooms.Remove(room.Id);
            if (room.Code.Length > 0) _byCode.Remove(room.Code);
            RoomCache.Remove(room.Id, room.Code);

            Console.WriteLine($"[방] {room} 닫음{(message.Length > 0 ? " — " + message : "")}");
        }

        private static void SendLobby(ClientSession s, string message)
        {
            _ = s.SendAsync(new RoomInfoPacket { Status = "lobby", Message = message });
        }

        // ═══════════════════════════════════════
        // 판 진행 — 카운트다운 → 판 → 결과
        // ═══════════════════════════════════════
        private void UpdateRooms()
        {
            if (_rooms.Count == 0) return;

            foreach (Room room in _rooms.Values.ToList())
            {
                if (DateTime.Now < room.PhaseEndsAt) continue;

                switch (room.State)
                {
                    case RoomState.Countdown:
                        StartRound(room);
                        break;

                    case RoomState.Playing:
                        EndRound(room, "시간 종료");
                        break;

                    case RoomState.Result:
                        CloseRoom(room, "시간 안에 둘 다 '한 판 더' 를 누르지 않아 방을 닫았습니다.");
                        break;
                }
            }
        }

        private void StartCountdown(Room room, string message)
        {
            room.State       = RoomState.Countdown;
            room.PhaseEndsAt = DateTime.Now.AddSeconds(COUNTDOWN_SECONDS);
            room.Items.Clear();

            // 두 사람을 맵 양쪽 끝에 세웁니다
            for (int i = 0; i < room.Members.Count; i++)
            {
                ClientSession m = room.Members[i];
                m.ResetForRound();
                m.X = i == 0 ? 3 : MAP_W - 4;
                m.Y = MAP_H / 2;
            }

            room.Broadcast(room.Info(message));

            // 기말 2단계 : 로딩 팁 — MySQL game_tips 에서 읽어 둔 것 중 하나
            string tip = GameData.RandomTip();
            if (tip.Length > 0) room.Broadcast(new ChatEchoPacket { Nickname = "팁", Message = tip });
            RoomCache.Save(room);
        }

        private void StartRound(Room room)
        {
            room.RoundNo++;
            room.State       = RoomState.Playing;
            room.StartedAt   = DateTime.Now;
            room.PhaseEndsAt = room.StartedAt.AddSeconds(RoundSeconds);
            room.Items.Clear();
            room.Events = new List<RoundEvent>();
            room.Leader = "";
            room.NextMagnetTick = _tick + MAGNET_SPAWN_TICKS;

            Console.WriteLine($"[판] {room} {room.RoundNo}판 시작 ({RoundSeconds}초) — {room.MemberNames}");

            room.Broadcast(new RoundStartPacket { RoundNo = room.RoundNo, Seconds = RoundSeconds });
            room.Broadcast(room.Info());
            BroadcastScore(room);
            RoomCache.Save(room);
        }

        /// <summary>
        /// 판 끝 — 순위를 매겨 알리고, DB 저장을 "맡긴다" (8주차 저장 큐 그대로)
        /// </summary>
        private void EndRound(Room room, string reason)
        {
            room.State       = RoomState.Result;
            room.PhaseEndsAt = DateTime.Now.AddSeconds(REMATCH_SECONDS);
            room.Items.Clear();

            // ── 순위 : 점수 높은 순, 같으면 먼저 접속한 순 ──
            var players = new List<ClientSession>(room.Members);
            players.Sort((a, b) => b.Score != a.Score ? b.Score.CompareTo(a.Score)
                                                      : a.PlayerId.CompareTo(b.PlayerId));

            var board = new StringBuilder();
            for (int i = 0; i < players.Count; i++)
            {
                if (board.Length > 0) board.Append('|');
                board.Append($"{i + 1},{players[i].Nickname},{players[i].Score}");
            }

            Console.WriteLine($"[판] {room} {room.RoundNo}판 끝 ({reason}) — " +
                              (players.Count > 0 ? $"1위 {players[0].Nickname} {players[0].Score}점" : "참가자 없음"));

            room.Broadcast(new RoundEndPacket
            {
                RoundNo   = room.RoundNo,
                Board     = board.ToString(),
                NextInSec = REMATCH_SECONDS,
            });
            room.Broadcast(room.Info(reason));

            foreach (var m in room.Members)
            {
                m.Held.Clear();          // 판이 끝나면 들고 있던 아이템은 사라집니다
                m.WantsRematch = false;
            }

            // ── 판 결과를 저장 큐에 넣기 (8주차 TODO 7 그대로) ──
            //   ★ 여기서 await 로 저장하면 틱 전체가 멈춥니다. 큐에 넣기만 합니다.
            var record = new MatchRecord
            {
                RoundNo   = room.RoundNo,
                StartedAt = room.StartedAt,
                EndedAt   = DateTime.Now,
                Events    = room.Events,
                RoomId    = room.Id,
                MapId     = GameData.MapId,
            };
            room.LastRecord = record;

            // 승자 : 1등이고 2등보다 점수가 높을 때만 (비기면 둘 다 승자 아님)
            bool clearWinner = players.Count == 1 || (players.Count > 1 && players[0].Score > players[1].Score);

            var seen = new HashSet<int>();
            for (int i = 0; i < players.Count; i++)
            {
                ClientSession s = players[i];
                if (s.DbPlayerId == 0) continue;           // 손님은 저장하지 않음
                if (!seen.Add(s.DbPlayerId)) continue;     // 같은 계정이 두 번이면 한 번만

                record.Entries.Add(new MatchEntry
                {
                    PlayerId = s.DbPlayerId,
                    Nickname = s.Nickname,
                    Score    = s.Score,
                    Ranking  = i + 1,
                    Coins    = s.Coins,
                    Gems     = s.Gems,
                    IsWinner = i == 0 && clearWinner,
                    Used     = s.Used,
                    Kept     = s.Kept,
                });
            }

            if (record.Entries.Count > 0)
            {
                if (SlowDbDemo)
                {
                    BlockingSaveForDemo(record);
                }
                else
                {
                    _saveQueue.Enqueue(record);
                    Console.WriteLine($"[판] {room} {room.RoundNo}판 결과를 저장 큐에 넣었습니다 ({record.Entries.Count}명)");
                }
            }

            RoomCache.Save(room);
        }

        /// <summary>
        /// 교수님 시연용 스위치 (10주차 그대로)
        /// --slowdb 를 붙이면 판 저장을 틱 안에서 "기다립니다".
        /// </summary>
        public static bool SlowDbDemo = false;

        private void BlockingSaveForDemo(MatchRecord record)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("[판] ✗ 틱 안에서 저장을 기다립니다 (--slowdb) — 게임이 멈춥니다");
            Console.ResetColor();

            var sw = System.Diagnostics.Stopwatch.StartNew();
            System.Threading.Thread.Sleep(2000);
            try { record.Saved.TrySetResult(MatchRepository.SaveAsync(record).GetAwaiter().GetResult()); }
            catch (Exception ex) { Console.WriteLine($"[판] 저장 실패 : {ex.Message}"); record.Saved.TrySetResult(0); }

            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"[판] ✗ 저장이 끝났습니다 — {sw.ElapsedMilliseconds}ms 동안 틱이 멈춰 있었습니다");
            Console.ResetColor();
        }

        private static double RoundTime(Room room)
            => Math.Round((DateTime.Now - room.StartedAt).TotalSeconds, 1);

        // ═══════════════════════════════════════
        // 아이템 — 스폰 · 획득 · 1회성 5초
        // ═══════════════════════════════════════
        private void SpawnItem(Room room)
        {
            if (room.Items.Count >= MAX_ITEMS) return;

            int type = _rng.Next(100) < GEM_PERCENT ? ItemKind.GEM : ItemKind.COIN;
            AddItem(room, type);
        }

        /// <summary>
        /// 기말 : 자석 — 10초마다 하나 (MAX_ITEMS 와 상관없이 나옵니다)
        /// </summary>
        private void SpawnMagnet(Room room)
        {
            AddItem(room, ItemKind.MAGNET);
            Console.WriteLine($"[아이템] {room} 자석 등장 (다음은 {MAGNET_SPAWN_SECONDS}초 뒤)");
        }

        private void AddItem(Room room, int type)
        {
            int id = ++_nextItemId;
            room.Items[id] = new Item
            {
                Id   = id,
                X    = _rng.Next(0, MAP_W),
                Y    = _rng.Next(0, MAP_H),
                Type = type,
            };
        }

        private void CheckPickups(Room room)
        {
            if (room.Items.Count == 0) return;

            var taken = new List<(ClientSession who, Item what)>();

            foreach (var s in room.Members)
            {
                // 자석 중이면 주위 2칸 안의 아이템을 "전부" 먹습니다 (판정은 서버 — 클라가 속일 수 없음)
                bool magnet = _tick < s.MagnetUntilTick;
                int  range  = magnet ? MAGNET_RANGE : PICK_RANGE;

                foreach (var item in room.Items.Values)
                {
                    if (Math.Abs(item.X - s.X) > range) continue;
                    if (Math.Abs(item.Y - s.Y) > range) continue;

                    taken.Add((s, item));
                    if (!magnet) break;      // 평소에는 한 틱에 하나만
                }
            }

            // ★ 먼저 찾은 사람이 가져갑니다 — 틱 루프가 혼자 돌기 때문에 순서가 확정됩니다
            bool scoreChanged = false;
            foreach (var (who, what) in taken)
            {
                if (!room.Items.Remove(what.Id)) continue;   // 이미 누가 가져감

                double t = RoundTime(room);

                if (ItemKind.IsSpecial(what.Type))
                {
                    // 1회성 아이템 : 점수 대신 "5초 동안 들고 있기"
                    who.Held[what.Type] = _tick + HOLD_TICKS;
                    _ = who.SendAsync(new HoldPacket { Kind = what.Type, Action = "get", Seconds = 5 });
                }
                else
                {
                    who.Score += what.Points;
                    if (what.Type == ItemKind.GEM) who.Gems++;
                    else                           who.Coins++;
                    scoreChanged = true;
                }

                // [10주차] 판 로그 — 아이템 먹음
                room.Events.Add(new RoundEvent
                {
                    T = t, Type = "pickup", Who = who.Nickname,
                    Item = ItemKind.Code(what.Type), Points = what.Points, X = what.X, Y = what.Y,
                });
                UpdateLeader(room, t);

                room.Broadcast(new TakenPacket
                {
                    ItemId   = what.Id,
                    PlayerId = who.PlayerId,
                    Nickname = who.Nickname,
                    ItemType = what.Type,
                    Points   = what.Points,
                });
            }

            if (scoreChanged) BroadcastScore(room);
        }

        /// <summary>
        /// 1회성 아이템 5초 판정 — 안 쓰고 버티면 +3
        /// </summary>
        private void CheckHeldItems(Room room)
        {
            bool changed = false;

            foreach (var s in room.Members)
            {
                if (s.Held.Count == 0) continue;

                foreach (var (kind, until) in s.Held.ToList())
                {
                    if (_tick < until) continue;

                    s.Held.Remove(kind);
                    s.Score += HOLD_BONUS;
                    s.Kept++;
                    changed = true;

                    _ = s.SendAsync(new HoldPacket { Kind = kind, Action = "bonus", Points = HOLD_BONUS });

                    double t = RoundTime(room);
                    room.Events.Add(new RoundEvent
                    {
                        T = t, Type = "keep", Who = s.Nickname, Item = ItemKind.Code(kind), Points = HOLD_BONUS,
                    });
                    UpdateLeader(room, t);
                }
            }

            if (changed) BroadcastScore(room);
        }

        /// <summary>[10주차] 판 로그 — 선두가 바뀜</summary>
        private static void UpdateLeader(Room room, double t)
        {
            ClientSession? top = null;
            foreach (var s in room.Members)
                if (top == null || s.Score > top.Score) top = s;

            if (top != null && top.Score > 0 && top.Nickname != room.Leader)
            {
                room.Leader = top.Nickname;
                room.Events.Add(new RoundEvent { T = t, Type = "lead", Who = top.Nickname, Score = top.Score });
            }
        }

        private static void BroadcastScore(Room room)
        {
            var sb = new StringBuilder();
            foreach (var s in room.Members)
            {
                if (sb.Length > 0) sb.Append('|');
                sb.Append($"{s.PlayerId},{s.Nickname},{s.Score}");
            }
            room.Broadcast(new ScorePacket { Board = sb.ToString() });
        }

        // ═══════════════════════════════════════
        // 알리기 — 방마다, 그 방 사람에게만
        //
        //   STATE|AckSeq|id,닉,x,y|id,닉,x,y|ME,스태미나,자석
        //   ITEMS|id,x,y,종류|...
        //
        //   ★ 맨 끝 ME 줄은 받는 사람 본인 상태입니다 (기말 추가)
        //     클라이언트가 달리기를 예측하려면 서버 스태미나를 알아야 합니다.
        //     "ME" 는 숫자가 아니라서 옛 클라이언트(TestClient)는 그냥 건너뜁니다.
        // ═══════════════════════════════════════
        private async Task BroadcastAsync(Room room)
        {
            if (room.Members.Count == 0) return;

            var body = new StringBuilder();
            bool any = false;

            foreach (var s in room.Members)
            {
                if (s.UdpEndPoint == null) continue;
                body.Append($"|{s.PlayerId},{s.Nickname},{s.X},{s.Y}");
                any = true;
            }

            if (!any) return;

            var items = new StringBuilder(UdpPacket.ITEMS);
            foreach (var it in room.Items.Values)
                items.Append($"|{it.Id},{it.X},{it.Y},{it.Type}");

            string bodyMsg  = body.ToString();
            string itemsMsg = items.ToString();

            foreach (var s in room.Members)
            {
                if (s.UdpEndPoint == null) continue;

                int magnet = _tick < s.MagnetUntilTick ? 1 : 0;

                string stateMsg = $"{UdpPacket.STATE}|{s.AckSeq}{bodyMsg}|ME,{s.Stamina},{magnet}";

                await _udp.SendToAsync(s.UdpEndPoint, stateMsg);
                await _udp.SendToAsync(s.UdpEndPoint, itemsMsg);
            }
        }
    }
}
