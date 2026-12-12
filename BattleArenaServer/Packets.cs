namespace BattleArenaServer
{
    /// <summary>TCP 패킷 종류</summary>
    public static class PacketType
    {
        // 클라이언트 → 서버
        public const int LOGIN = 1;
        public const int CHAT  = 2;

        // ── 기말 : 방 · 아이템 사용 (클라이언트 → 서버) ──
        public const int QUICK_MATCH = 3;   // 빠른 매칭 — 자리 있는 방에 들어가거나 새로 만들기
        public const int CREATE_ROOM = 4;   // 사설 방 만들기 — 초대 코드를 받음
        public const int JOIN_ROOM   = 5;   // 초대 코드로 들어가기          { Code }
        public const int REMATCH     = 6;   // 결과 화면에서 한 판 더 / 나가기 { Want : 1 · 0 }
        public const int USE_ITEM    = 7;   // 1회성 아이템 쓰기 (E 자석)      { Kind : 2 }
        public const int LEAVE_ROOM  = 8;   // 방에서 나가 로비로
        public const int RANK_REQ    = 9;   // 랭킹 보여 줘 (로비 · 결과 화면에서 Tab)

        // 서버 → 클라이언트
        public const int WELCOME    = 11;
        public const int CHAT_ECHO  = 12;
        public const int PLAYER_IN  = 20;
        public const int PLAYER_OUT = 21;

        // ── 6주차 추가 ──
        //   놓치면 점수가 틀어지는 것들이라 TCP로 보냅니다
        public const int TAKEN = 30;   // 누가 어떤 아이템을 먹었다
        public const int SCORE = 31;   // 전체 점수판

        // ── 8주차 추가 ──
        //   판(라운드)은 서버가 시작하고 서버가 끝냅니다.
        //   클라이언트는 신호를 받아서 화면만 바꿉니다.
        public const int ROUND_START = 40;   // 판 시작 — 남은 시간
        public const int ROUND_END   = 41;   // 판 끝   — 최종 순위

        // ── 기말 추가 (서버 → 클라이언트) ──
        public const int HOLD      = 32;   // 내 1회성 아이템 상태 (얻음 · 씀 · 5초 지나 보너스)
        public const int EFFECT    = 34;   // 누가 아이템을 써서 효과가 생겼다 (자석)
        public const int ROOM_INFO = 50;   // 방 상태 (로비 · 대기 · 카운트다운 · 진행 · 결과)
        public const int RANK_LIST = 51;   // 랭킹 TOP 10 + 내 순위 (RANK_REQ 의 답)
    }

    /// <summary>
    /// 아이템 종류 (기말)
    ///
    ///   0 코인   1점                바로 점수
    ///   1 보석   5점                바로 점수
    ///   2 자석   E 키   3초 동안 주위 2칸 안의 아이템을 전부 끌어당겨 먹음
    ///
    ///   자석은 "1회성 아이템" 입니다. 주우면 5초 동안 들고 있습니다.
    ///     · 5초 안에 쓰면     효과가 생기고 점수 -2
    ///     · 안 쓰고 5초 지나면 점수 +3
    ///   쓸지 말지가 이 게임의 선택입니다. 판정은 전부 서버가 합니다.
    /// </summary>
    public static class ItemKind
    {
        public const int COIN   = 0;
        public const int GEM    = 1;
        public const int MAGNET = 2;

        public static bool IsSpecial(int kind) => kind == MAGNET;

        public static string Code(int kind) => kind switch
        {
            COIN   => "coin",
            GEM    => "gem",
            MAGNET => "magnet",
            _      => "unknown",
        };

        /// <summary>"coin" → 0 (item_types.code → item_types.id)</summary>
        public static int FromCode(string code) => code switch
        {
            "coin"   => COIN,
            "gem"    => GEM,
            "magnet" => MAGNET,
            _        => -1,
        };

        public static string Korean(int kind) => kind switch
        {
            COIN   => "코인",
            GEM    => "보석",
            MAGNET => "자석",
            _      => "?",
        };
    }

    /// <summary>
    /// UDP 패킷 종류 (문자열 기반)
    ///
    /// ★ 오늘 MOVE 의 의미가 바뀝니다
    ///
    ///   5주차  MOVE|id|시퀀스|X|Y        "나 여기 있어"   (좌표)
    ///   6주차  MOVE|id|시퀀스|DX|DY      "이쪽으로 갈래"  (방향)
    ///
    /// 좌표를 받으면 서버는 받아 적을 수밖에 없습니다.
    /// 방향만 받으면 좌표는 서버가 계산합니다.
    ///
    /// ★ STATE 도 같이 바뀝니다
    ///
    ///   5주차  STATE|id,닉,x,y|...
    ///   6주차  STATE|AckSeq|id,닉,x,y|...
    ///                 ↑
    ///          "네 입력 몇 번까지 썼다" 는 영수증
    ///
    /// 받는 사람마다 AckSeq 값이 다릅니다.
    /// 이 번호가 있어야 클라이언트가 자기 예측을 맞춰볼 수 있습니다.
    /// 없으면 예측은 그냥 추측이 됩니다.
    /// </summary>
    public static class UdpPacket
    {
        public const string MOVE  = "MOVE";
        public const string STATE = "STATE";
        public const string ITEMS = "ITEMS";
    }

    public class LoginPacket
    {
        public int    Type     { get; set; } = PacketType.LOGIN;
        public string Nickname { get; set; } = "";
    }

    public class ChatPacket
    {
        public int    Type    { get; set; } = PacketType.CHAT;
        public string Message { get; set; } = "";
    }

    public class WelcomePacket
    {
        public int    Type     { get; set; } = PacketType.WELCOME;
        public int    PlayerId { get; set; }
        public string Message  { get; set; } = "";

        // ── 8주차 추가 ──
        /// <summary>서버가 확정한 닉네임 (DB 에 있는 이름)</summary>
        public string Nickname  { get; set; } = "";
        /// <summary>DB 에 저장된 최고 점수 (DB 가 없으면 0)</summary>
        public int    BestScore { get; set; }
    }

    public class ChatEchoPacket
    {
        public int    Type     { get; set; } = PacketType.CHAT_ECHO;
        public string Nickname { get; set; } = "";
        public string Message  { get; set; } = "";
    }

    public class NoticePacket
    {
        public int    Type    { get; set; }
        public string Message { get; set; } = "";
    }

    // ═══════════════════════════════════════
    // 6주차 추가
    // ═══════════════════════════════════════

    /// <summary>아이템 획득 알림</summary>
    public class TakenPacket
    {
        public int    Type     { get; set; } = PacketType.TAKEN;
        public int    ItemId   { get; set; }
        public int    PlayerId { get; set; }
        public string Nickname { get; set; } = "";

        // ── 8주차 추가 ──
        public int    ItemType { get; set; }   // 0 코인, 1 보석
        public int    Points   { get; set; }   // 1 또는 5
    }

    /// <summary>
    /// 점수판
    ///
    /// Board 형식 : "1,홍길동,5|3,철수,2"
    /// </summary>
    public class ScorePacket
    {
        public int    Type  { get; set; } = PacketType.SCORE;
        public string Board { get; set; } = "";
    }

    // ═══════════════════════════════════════
    // 8주차 추가 — 판 진행
    // ═══════════════════════════════════════

    /// <summary>판 시작 (중간에 들어온 사람에게는 남은 시간으로 보냅니다)</summary>
    public class RoundStartPacket
    {
        public int Type    { get; set; } = PacketType.ROUND_START;
        public int RoundNo { get; set; }
        public int Seconds { get; set; }
    }

    /// <summary>
    /// 판 끝
    ///
    /// Board 형식 : "순위,닉네임,점수|순위,닉네임,점수"
    ///             예) "1,홍길동,23|2,철수,12"
    /// </summary>
    public class RoundEndPacket
    {
        public int    Type      { get; set; } = PacketType.ROUND_END;
        public int    RoundNo   { get; set; }
        public string Board     { get; set; } = "";
        public int    NextInSec { get; set; }
    }

    // ═══════════════════════════════════════
    // 기말 추가 — 방 · 1회성 아이템
    // ═══════════════════════════════════════

    public class JoinRoomPacket
    {
        public int    Type { get; set; } = PacketType.JOIN_ROOM;
        public string Code { get; set; } = "";
    }

    public class RematchPacket
    {
        public int Type { get; set; } = PacketType.REMATCH;
        public int Want { get; set; }      // 1 한 판 더 · 0 나가기
    }

    public class UseItemPacket
    {
        public int Type { get; set; } = PacketType.USE_ITEM;
        public int Kind { get; set; }      // ItemKind.MAGNET
    }

    /// <summary>
    /// 방 상태
    ///
    ///   Status   lobby · waiting · countdown · playing · result
    ///   Members  "홍길동,김철수"
    ///   Code     사설 방이면 초대 코드 (빠른 매칭 방은 "")
    /// </summary>
    public class RoomInfoPacket
    {
        public int    Type    { get; set; } = PacketType.ROOM_INFO;
        public int    RoomId  { get; set; }
        public string Code    { get; set; } = "";
        public string Status  { get; set; } = "lobby";
        public string Members { get; set; } = "";
        public int    Seconds { get; set; }     // countdown · result 에서 남은 초
        public string Message { get; set; } = "";
    }

    /// <summary>
    /// 내 1회성 아이템 상태 (나에게만)
    ///
    ///   Action   get    주웠다 (Seconds 동안 들고 있음)
    ///            use    썼다   (Points 는 -2)
    ///            bonus  안 쓰고 버텼다 (Points 는 +3)
    /// </summary>
    public class HoldPacket
    {
        public int    Type    { get; set; } = PacketType.HOLD;
        public int    Kind    { get; set; }
        public string Action  { get; set; } = "";
        public int    Seconds { get; set; }
        public int    Points  { get; set; }
    }

    /// <summary>아이템 효과 (방 전체에)</summary>
    public class EffectPacket
    {
        public int    Type     { get; set; } = PacketType.EFFECT;
        public int    PlayerId { get; set; }   // 쓴 사람
        public string Nickname { get; set; } = "";
        public int    Kind     { get; set; }
        public int    Seconds  { get; set; }
    }

    // ═══════════════════════════════════════
    // 기말 추가 — 게임 안에서 랭킹 보기
    // ═══════════════════════════════════════

    /// <summary>
    /// 랭킹 (RANK_REQ 의 답 · 요청한 사람에게만)
    ///
    ///   Board    "순위,점수,닉네임|순위,점수,닉네임"   예) "1,40,홍길동|2,23,김철수"
    ///            ★ 닉네임을 맨 뒤에 둡니다 — 닉네임에 쉼표가 있어도 Split(',', 3) 으로 안전
    ///   MyRank   내 순위 (1위부터) · 랭킹에 없으면 0 (아직 판을 안 함)
    ///   MyScore  내 최고 점수
    ///   Total    랭킹에 있는 사람 수
    ///   Source   "Redis" (Sorted Set) · Redis 가 없으면 "MySQL"
    /// </summary>
    public class RankListPacket
    {
        public int    Type    { get; set; } = PacketType.RANK_LIST;
        public string Board   { get; set; } = "";
        public int    MyRank  { get; set; }
        public int    MyScore { get; set; }
        public int    Total   { get; set; }
        public string Source  { get; set; } = "";
        public string Message { get; set; } = "";
    }
}
