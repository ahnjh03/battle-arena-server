using System;
using System.Net.Sockets;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace BattleArenaServer
{
    /// <summary>
    /// 클라이언트 한 명과의 연결을 담당
    ///
    /// 클라이언트가 접속할 때마다 이 객체가 하나씩 만들어집니다.
    /// 100명이 접속하면 ClientSession 객체도 100개가 됩니다.
    /// </summary>
    public class ClientSession
    {
        public int    PlayerId { get; private set; }
        public string Nickname { get; private set; } = "Unknown";

        // ── 5주차 추가 : 위치 정보 ──
        public int X { get; set; }
        public int Y { get; set; }

        /// <summary>
        /// 이 플레이어의 UDP 주소
        ///
        /// TCP 소켓과 UDP 주소는 별개입니다.
        /// 클라이언트가 UDP로 첫 MOVE 패킷을 보내면 그때 채워집니다.
        /// </summary>
        public System.Net.EndPoint? UdpEndPoint { get; set; }

        /// <summary>
        /// 마지막으로 받은 시퀀스 번호
        ///
        /// UDP는 순서를 보장하지 않아서
        /// 이것보다 작은 번호가 오면 오래된 패킷이므로 버립니다.
        /// </summary>
        public int LastSeq { get; set; }

        /// <summary>
        /// 마지막으로 "실제로 반영한" 시퀀스 번호 (6주차 추가)
        ///
        /// LastSeq 와 헷갈리기 쉬운데 역할이 다릅니다.
        ///
        ///   LastSeq   받아본 중 가장 큰 번호   — 중복·역순 패킷을 걸러내는 용도
        ///   AckSeq    걸음에 써먹은 번호       — 클라이언트에게 돌려주는 영수증
        ///
        /// 입력은 줄에 쌓여 있다가 틱마다 하나씩 쓰이므로
        /// 보통 AckSeq 가 LastSeq 보다 몇 개 뒤처져 있습니다.
        ///
        /// 이 값을 STATE 로 보내주면 클라이언트가
        /// "서버는 내 152번까지 처리했다" 를 알고
        /// 그 이후 입력만 다시 적용해 자기 예측을 맞춥니다.
        /// </summary>
        public int AckSeq { get; set; }

        /// <summary>
        /// 다음 걸음이 가능해지는 틱 (6주차 추가)
        ///
        /// 걸음을 옮길 때마다 "지금 틱 + STEP_TICKS" 로 밀어둡니다.
        /// 그 틱이 되기 전에는 입력이 쌓여 있어도 움직이지 않습니다.
        ///
        /// 이 한 줄이 속도핵을 막습니다.
        /// 클라이언트가 초당 300번 보내도 걸음 수는 서버가 셉니다.
        /// </summary>
        public long NextStepTick { get; set; }

        /// <summary>
        /// 모은 아이템 개수 (6주차 추가)
        ///
        /// 이 값도 서버만 바꿉니다.
        /// 클라이언트는 결과를 받아서 보여주기만 합니다.
        /// </summary>
        public int Score { get; set; }

        // ── 8주차 추가 ──

        /// <summary>
        /// DB 의 players.id (로그인할 때 채워집니다)
        ///
        /// ★ PlayerId 와 헷갈리지 마세요
        ///
        ///   PlayerId     접속할 때마다 새로 받는 번호   1, 2, 3 ...   (서버를 끄면 사라짐)
        ///   DbPlayerId   DB 에 영원히 남는 번호         홍길동 = 1    (언제 들어와도 같음)
        ///
        /// 판 결과를 저장할 때는 DbPlayerId 를 씁니다.
        /// 0 이면 DB 없이 들어온 손님입니다. 결과가 저장되지 않습니다.
        /// </summary>
        public int DbPlayerId { get; set; }

        /// <summary>DB 에 저장된 최고 점수 (로그인할 때 읽어 옴)</summary>
        public int BestScore { get; set; }

        /// <summary>이번 판에 먹은 코인 · 보석 개수</summary>
        public int Coins { get; set; }
        public int Gems  { get; set; }

        // ── 기말 추가 ──

        /// <summary>지금 들어가 있는 방 (로비면 null) — 틱 루프만 바꿉니다</summary>
        public Room? Room { get; set; }

        /// <summary>달리기 스태미나 (0 ~ GameLoop.STAMINA_MAX)</summary>
        public int Stamina { get; set; } = GameLoop.STAMINA_MAX;

        /// <summary>효과가 끝나는 틱 — 지금 틱보다 크면 효과 중</summary>
        public long MagnetUntilTick { get; set; }

        /// <summary>마지막으로 달린 틱 — 달리는 동안에는 스태미나가 차지 않습니다</summary>
        public long LastRunTick { get; set; } = -1000;

        /// <summary>
        /// 들고 있는 1회성 아이템 — 종류 → 5초가 끝나는 틱
        ///
        /// 종류마다 하나씩만 들 수 있습니다 (지금은 자석 하나 · E 키).
        /// 같은 종류를 또 주우면 5초가 다시 시작됩니다.
        /// </summary>
        public System.Collections.Generic.Dictionary<int, long> Held { get; } = new();

        /// <summary>이번 판에 1회성 아이템을 쓴 횟수 · 안 쓰고 버틴 횟수</summary>
        public int Used    { get; set; }
        public int Kept    { get; set; }

        /// <summary>결과 화면에서 "한 판 더" 를 눌렀나</summary>
        public bool WantsRematch { get; set; }

        /// <summary>판이 바뀔 때 개인 상태를 처음으로</summary>
        public void ResetForRound()
        {
            Score = 0; Coins = 0; Gems = 0; Used = 0; Kept = 0;
            Stamina = GameLoop.STAMINA_MAX;
            MagnetUntilTick = 0;
            Held.Clear();
            WantsRematch = false;
        }

        public bool IsConnected => _isConnected;

        /// <summary>닉네임 최대 길이 — players.nickname VARCHAR(20) 과 같아야 합니다</summary>
        public const int MAX_NICKNAME = 20;

        private readonly Socket _socket;
        private bool _isConnected = true;
        private bool _loggedIn;

        public ClientSession(Socket socket, int playerId)
        {
            _socket   = socket;
            PlayerId  = playerId;
        }

        // ═══════════════════════════════════════
        // 수신 루프 — 클라이언트가 보낸 패킷을 계속 받음
        // ═══════════════════════════════════════
        public async Task RunAsync()
        {
            Console.WriteLine($"[접속] ID:{PlayerId}  {_socket.RemoteEndPoint}");

            try
            {
                while (_isConnected)
                {
                    // 패킷 하나 받기
                    string? json = await PacketHelper.ReceiveAsync(_socket);

                    // null이면 연결이 끊긴 것
                    if (json == null) break;

                    Console.WriteLine($"[수신] ID:{PlayerId}  {json}");

                    // 패킷 처리
                    await HandlePacketAsync(json);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[에러] ID:{PlayerId}  {ex.Message}");
            }
            finally
            {
                Disconnect();
            }
        }

        // ═══════════════════════════════════════
        // 패킷 처리
        // ═══════════════════════════════════════
        private async Task HandlePacketAsync(string json)
        {
            // JSON에서 Type만 먼저 꺼내기
            dynamic? packet = JsonConvert.DeserializeObject(json);
            if (packet == null) return;

            int type = (int)packet.Type;

            switch (type)
            {
                case PacketType.LOGIN:
                    await HandleLoginAsync(json);
                    break;

                // ── 기말 : 방 · 아이템 ──
                //   여기서는 방을 직접 건드리지 않습니다.
                //   "할 일" 을 틱 루프에 맡기고(Post) 바로 돌아옵니다.
                //   방 · 점수 · 아이템은 틱 루프 혼자 바꾸므로 lock 이 필요 없습니다. (6주차와 같은 원칙)
                case PacketType.QUICK_MATCH:
                    if (!_loggedIn) break;
                    GameServer.Instance.Loop.Post(() => GameServer.Instance.Loop.QuickMatch(this));
                    break;

                case PacketType.CREATE_ROOM:
                    if (!_loggedIn) break;
                    GameServer.Instance.Loop.Post(() => GameServer.Instance.Loop.CreatePrivateRoom(this));
                    break;

                case PacketType.JOIN_ROOM:
                {
                    if (!_loggedIn) break;
                    JoinRoomPacket? p = JsonConvert.DeserializeObject<JoinRoomPacket>(json);
                    string code = (p?.Code ?? "").Trim().ToUpperInvariant();

                    // 초대 코드 → 방 번호 는 Redis 에서 찾습니다 (기다려도 되는 곳 : 이 사람 전용 루프)
                    int? roomId = await RoomCache.FindRoomIdAsync(code);
                    GameServer.Instance.Loop.Post(() => GameServer.Instance.Loop.JoinByCode(this, code, roomId));
                    break;
                }

                case PacketType.REMATCH:
                {
                    if (!_loggedIn) break;
                    RematchPacket? p = JsonConvert.DeserializeObject<RematchPacket>(json);
                    bool want = p != null && p.Want != 0;
                    GameServer.Instance.Loop.Post(() => GameServer.Instance.Loop.Rematch(this, want));
                    break;
                }

                case PacketType.USE_ITEM:
                {
                    if (!_loggedIn) break;
                    UseItemPacket? p = JsonConvert.DeserializeObject<UseItemPacket>(json);
                    if (p == null) break;
                    int kind = p.Kind;
                    GameServer.Instance.Loop.Post(() => GameServer.Instance.Loop.UseItem(this, kind));
                    break;
                }

                case PacketType.LEAVE_ROOM:
                    if (!_loggedIn) break;
                    GameServer.Instance.Loop.Post(() => GameServer.Instance.Loop.LeaveRoom(this, "나가기"));
                    break;

                // ── 기말 : 게임 안에서 랭킹 보기 ──
                //   랭킹은 방 · 점수를 바꾸지 않고 "읽기만" 하므로 틱 루프에 맡기지 않습니다.
                //   이 사람 전용 수신 루프에서 Redis 를 기다렸다가 이 사람에게만 답합니다.
                case PacketType.RANK_REQ:
                    if (!_loggedIn) break;
                    await SendRankingAsync();
                    break;

                default:
                    Console.WriteLine($"[경고] 모르는 패킷 타입: {type}");
                    break;
            }
        }

        /// <summary>
        /// 로그인 처리
        ///
        /// ── 8주차 : DB 에서 플레이어를 찾거나 만듭니다 ──
        ///
        ///   여기서는 await 로 DB 를 기다려도 됩니다.
        ///   이 함수는 "이 사람 전용" 수신 루프에서 돌기 때문에
        ///   기다리는 동안 멈추는 건 이 사람의 로그인뿐입니다.
        ///   게임 루프(GameLoop)는 계속 돕니다.
        /// </summary>
        private async Task HandleLoginAsync(string json)
        {
            if (_loggedIn) return;     // 로그인은 한 번만

            LoginPacket? login = JsonConvert.DeserializeObject<LoginPacket>(json);
            if (login == null) return;

            // ── 1. 닉네임 검사 — DB 에 보내기 전에 ──
            //   VARCHAR(20) 보다 길면 MySQL 이 1406 에러로 거부합니다.
            //   DB 까지 가기 전에 서버가 먼저 막습니다.
            string nick = (login.Nickname ?? "").Trim();
            if (nick.Length == 0)            nick = $"Player{PlayerId}";
            if (nick.Length > MAX_NICKNAME)  nick = nick.Substring(0, MAX_NICKNAME);

            Nickname = nick;
            string greeting;

            // ── 2. DB 에서 찾거나 만들기 ──
            if (Db.IsAvailable)
            {
                try
                {
                    PlayerRecord player = await PlayerRepository.LoginAsync(nick);

                    // ── 같은 계정이 이미 접속해 있으면 막기 ──
                    //   한 판에 같은 플레이어가 두 줄이면 match_results 의 기본키가 겹쳐
                    //   그 판 저장이 통째로 실패합니다.
                    //   "확인하고 등록" 을 한 번에(TryAdd) 해야 두 명이 동시에 들어와도 안 겹칩니다.
                    if (!GameServer.Instance.TryClaimAccount(player.Id, PlayerId))
                    {
                        Console.WriteLine($"[로그인] 거부 — {player.Nickname} 은(는) 이미 접속 중");
                        await SendAsync(new NoticePacket
                        {
                            Type    = PacketType.PLAYER_OUT,
                            Message = $"{player.Nickname} 계정은 이미 접속 중입니다."
                        });
                        Disconnect();
                        return;
                    }

                    DbPlayerId = player.Id;
                    Nickname   = player.Nickname;     // ★ DB 에 있는 이름이 진짜입니다
                    BestScore  = player.BestScore;

                    greeting = player.GamesPlayed == 0
                        ? $"{Nickname}님, 처음 오셨네요! 환영합니다."
                        : $"{Nickname}님, 다시 오셨네요! 최고 점수 {player.BestScore}점 · {player.GamesPlayed}판";

                    // ── 9주차 : 전체 순위 붙이기 (Redis) ──
                    greeting += await RankTextAsync(Nickname);

                    // ── 10주차 : 지난 판 기록 붙이기 (MongoDB) ──
                    greeting += await LastMatchTextAsync(Nickname);
                }
                catch (NotImplementedException ex)
                {
                    // 아직 TODO 를 안 채운 경우
                    Console.WriteLine($"[DB] {ex.Message} 가 비어 있습니다 — 손님으로 입장");
                    DbPlayerId = 0;
                    greeting   = $"{Nickname}님, 환영합니다. (서버 로그인 코드 작성 중 — 저장되지 않습니다)";
                }
                catch (Exception ex)
                {
                    // DB 가 죽어 있어도 게임은 됩니다. 저장만 안 됩니다.
                    Console.WriteLine($"[DB] 로그인 실패 — 손님으로 입장 : {ex.Message}");
                    DbPlayerId = 0;
                    greeting   = $"{Nickname}님, 환영합니다. (DB 연결 실패 — 이번 판은 저장되지 않습니다)";
                }
            }
            else
            {
                greeting = $"{Nickname}님, 환영합니다. (DB 없이 실행 중 — 저장되지 않습니다)";
            }

            Console.WriteLine($"[로그인] {Nickname} (접속번호 {PlayerId} · DB id {DbPlayerId})");

            // ── 기말 2단계 : 로그인 기록 → MongoDB login_logs (기다리지 않음) ──
            string ip = (_socket.RemoteEndPoint as System.Net.IPEndPoint)?.Address.ToString() ?? "";
            _ = ActivityLogRepository.InsertLoginAsync(DbPlayerId, Nickname, ip);

            // 1. 본인에게 환영 메시지
            await SendAsync(new WelcomePacket
            {
                PlayerId  = PlayerId,
                Message   = greeting,
                Nickname  = Nickname,
                BestScore = BestScore,
            });

            _loggedIn = true;

            // ── 기말 : 로그인하면 로비로 ──
            //   예전에는 들어오자마자 모두가 한 판에 섞였습니다.
            //   이제는 빠른 매칭 · 사설 방 중에서 고릅니다. (README 기획 "게임을 켰다")
            await SendAsync(new RoomInfoPacket
            {
                Status  = "lobby",
                Message = "1 빠른 매칭 · 2 방 만들기 · 3 초대 코드로 참가 · Tab 랭킹",
            });

            // 2. 다른 사람들에게 입장 알림
            GameServer.Instance.Broadcast(new NoticePacket
            {
                Type    = PacketType.PLAYER_IN,
                Message = $"{Nickname}님이 입장했습니다."
            }, exceptPlayerId: PlayerId);
        }

        /// <summary>마지막으로 랭킹을 보낸 시각 — 너무 자주 요청하면 무시합니다 (도배 방어)</summary>
        private DateTime _lastRankAt = DateTime.MinValue;
        private const int RANK_COOLDOWN_MS = 500;
        private const int RANK_TOP_N       = 10;

        /// <summary>
        /// [기말] 랭킹 TOP 10 + 내 순위를 이 사람에게 보냅니다
        ///
        ///   Redis 가 있으면  Sorted Set 에서   ZREVRANGE ba:rank:best 0 9 WITHSCORES
        ///                                      ZREVRANK  ba:rank:best 내닉네임
        ///                                      ZSCORE    ba:rank:best 내닉네임
        ///                                      ZCARD     ba:rank:best
        ///   Redis 가 없으면  MySQL players 에서 (8주차 RankingRepository.TopAsync)
        ///
        ///   ★ 순위는 서버가 정합니다. 클라이언트는 받은 글자를 보여 주기만 합니다.
        /// </summary>
        private async Task SendRankingAsync()
        {
            DateTime now = DateTime.UtcNow;
            if ((now - _lastRankAt).TotalMilliseconds < RANK_COOLDOWN_MS) return;
            _lastRankAt = now;

            var reply = new RankListPacket { MyScore = BestScore };

            try
            {
                if (RedisCache.IsAvailable)
                {
                    var top = await RankingCache.TopAsync(RANK_TOP_N);
                    reply.Board  = string.Join("|", top.ConvertAll(e => $"{e.Rank},{e.Score},{e.Nickname}"));
                    reply.Total  = (int)await RankingCache.CountAsync();
                    reply.Source = "Redis";

                    int? myRank = await RankingCache.RankOfAsync(Nickname);
                    reply.MyRank = myRank ?? 0;

                    double? myScore = await RedisCache.Db0.SortedSetScoreAsync(RankingCache.KEY, Nickname);
                    if (myScore != null) reply.MyScore = (int)myScore.Value;
                }
                else if (Db.IsAvailable)
                {
                    var top = await RankingRepository.TopAsync(RANK_TOP_N);
                    var rows = new System.Collections.Generic.List<string>();
                    for (int i = 0; i < top.Count; i++)
                        rows.Add($"{i + 1},{top[i].BestScore},{top[i].Nickname}");
                    reply.Board   = string.Join("|", rows);
                    reply.Total   = top.Count;
                    reply.Source  = "MySQL";
                    reply.Message = "Redis 가 꺼져 있어 MySQL 에서 읽었습니다 (내 순위 없음)";
                }
                else
                {
                    reply.Message = "DB 없이 실행 중이라 랭킹이 없습니다.";
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[랭킹] {Nickname} 요청 실패 : {ex.Message}");
                reply.Message = "랭킹을 읽지 못했습니다.";
            }

            Console.WriteLine($"[랭킹] {Nickname} 에게 TOP {RANK_TOP_N} 보냄 ({reply.Source} · 내 순위 {reply.MyRank})");
            await SendAsync(reply);
        }

        // ═══════════════════════════════════════
        // 전송
        // ═══════════════════════════════════════
        /// <summary>
        /// [9주차] 인사말 뒤에 붙일 전체 순위 — " · 전체 2위"
        ///
        /// Redis 가 없거나, 랭킹에 없거나(판을 안 해 봄), 실패하면 빈 문자열.
        /// ★ 순위 하나 못 읽었다고 로그인이 실패하면 안 됩니다.
        /// </summary>
        private static async Task<string> RankTextAsync(string nickname)
        {
            if (!RedisCache.IsAvailable) return "";

            try
            {
                // ═══════════════════════════════════════
                // [9주차 TODO 7 · 완성] 로그인 인사에 전체 순위
                //
                //   int? rank = await RankingCache.RankOfAsync(nickname);
                //   rank 가 있으면 " · 전체 N위", 없으면 ""
                // ═══════════════════════════════════════
                int? rank = await RankingCache.RankOfAsync(nickname);
                return rank == null ? "" : $" · 전체 {rank}위";
            }
            catch (Exception)
            {
                return "";
            }
        }

        /// <summary>
        /// [10주차] 인사말 뒤에 붙일 지난 판 기록 — " · 지난 판 2위 (18점 · 보석 2개)"
        ///
        /// MongoDB 가 없거나, 판 기록이 없거나, 실패하면 빈 문자열.
        /// </summary>
        private static async Task<string> LastMatchTextAsync(string nickname)
        {
            if (!MongoStore.IsAvailable) return "";

            try
            {
                // ═══════════════════════════════════════
                // TODO 6 : 로그인 인사에 지난 판 기록
                //
                //   1. var recent = await MatchLogRepository.RecentByNicknameAsync(nickname, 1);   ← TODO 3
                //   2. 없으면 ""
                //   3. 있으면 그 판의 players 중 내 것을 찾아서
                //        LogPlayer me = recent[0].Players.Find(p => p.Nickname == nickname)!;
                //        return $" · 지난 판 {me.Ranking}위 ({me.Score}점 · 보석 {me.Gems}개)";
                // ═══════════════════════════════════════
                var recent = await MatchLogRepository.RecentByNicknameAsync(nickname, 1);
                if (recent.Count == 0) return "";

                LogPlayer? me = recent[0].Players.Find(p => p.Nickname == nickname);
                return me == null ? "" : $" · 지난 판 {me.Ranking}위 ({me.Score}점 · 보석 {me.Gems}개)";
            }
            catch (Exception)
            {
                return "";
            }
        }

        public async Task SendAsync(object packet)
        {
            if (!_isConnected) return;

            try
            {
                await PacketHelper.SendAsync(_socket, packet);
            }
            catch
            {
                Disconnect();
            }
        }

        // ═══════════════════════════════════════
        // 연결 종료
        // ═══════════════════════════════════════
        public void Disconnect()
        {
            if (!_isConnected) return;
            _isConnected = false;

            Console.WriteLine($"[퇴장] {Nickname} (ID:{PlayerId})");

            try
            {
                _socket.Shutdown(SocketShutdown.Both);
                _socket.Close();
            }
            catch { }

            // ── 기말 : 방에서 빼기 — 틱 루프에 맡깁니다 ──
            GameServer.Instance.Loop.Post(() => GameServer.Instance.Loop.LeaveRoom(this, "접속 끊김"));

            // 서버에서 제거
            GameServer.Instance.RemoveSession(PlayerId);
            if (DbPlayerId != 0)
                GameServer.Instance.ReleaseAccount(DbPlayerId, PlayerId);

            // 다른 사람들에게 퇴장 알림
            GameServer.Instance.Broadcast(new NoticePacket
            {
                Type    = PacketType.PLAYER_OUT,
                Message = $"{Nickname}님이 나갔습니다."
            });
        }
    }
}
