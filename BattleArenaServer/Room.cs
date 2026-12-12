using System;
using System.Collections.Generic;

namespace BattleArenaServer
{
    /// <summary>방의 단계</summary>
    public enum RoomState
    {
        Waiting,     // 한 명이 상대를 기다리는 중
        Countdown,   // 두 명이 모임 — 3초 뒤 시작
        Playing,     // 판 진행 중 (60초)
        Result,      // 판 끝 — 한 판 더 / 나가기 를 기다리는 중
    }

    /// <summary>
    /// ═══════════════════════════════════════════════
    ///  [기말] 방 하나 = 2명이 하는 판 하나
    ///
    ///  10주차까지는 서버 전체가 "한 판" 이었습니다.
    ///  접속한 모두가 같은 맵 · 같은 아이템 · 같은 타이머를 썼습니다.
    ///
    ///  우리 게임(배틀 아레나 기획)은 "한 방에 2명 · 한 판 60초" 입니다.
    ///  그래서 판에 딸린 것들을 전부 방 안으로 옮겼습니다.
    ///
    ///      10주차 GameLoop 에 있던 것       기말 Room 에 있는 것
    ///      _items · _nextItemId            Items
    ///      _inRound · _roundNo             State · RoundNo
    ///      _roundStartedAt · _phaseEndsAt  StartedAt · PhaseEndsAt
    ///      _events · _leader               Events · Leader
    ///
    ///  ★ Room 은 데이터만 들고 있습니다.
    ///    바꾸는 건 전부 GameLoop 의 틱 안에서만 합니다 → lock 이 필요 없습니다.
    /// ═══════════════════════════════════════════════
    /// </summary>
    public class Room
    {
        public const int MAX_MEMBERS = 2;

        public int    Id        { get; }
        public bool   IsPrivate { get; }
        public string Code      { get; }       // 사설 방 초대 코드 (빠른 매칭 방은 "")

        public RoomState State  { get; set; } = RoomState.Waiting;
        public int       RoundNo { get; set; }

        public readonly List<ClientSession> Members = new List<ClientSession>();

        // ── 판 상태 ──
        public readonly Dictionary<int, Item> Items = new Dictionary<int, Item>();
        public DateTime         StartedAt;
        public DateTime         PhaseEndsAt;      // 카운트다운 끝 · 판 끝 · 결과 화면 끝
        public List<RoundEvent> Events = new List<RoundEvent>();
        public string           Leader = "";
        public long             NextMagnetTick;   // 기말 : 다음 자석이 나올 틱 (10초마다)
        public MatchRecord?     LastRecord;       // 기말 2단계 : 방금 끝난 판 (wants_rematch 저장용)

        public Room(int id, bool isPrivate, string code)
        {
            Id        = id;
            IsPrivate = isPrivate;
            Code      = code;
        }

        public bool IsFull  => Members.Count >= MAX_MEMBERS;
        public bool IsEmpty => Members.Count == 0;

        public string StatusText => State switch
        {
            RoomState.Waiting   => "waiting",
            RoomState.Countdown => "countdown",
            RoomState.Playing   => "playing",
            RoomState.Result    => "result",
            _                   => "unknown",
        };

        public string MemberNames => string.Join(",", Members.ConvertAll(m => m.Nickname));

        public int RemainSeconds =>
            Math.Max(0, (int)Math.Ceiling((PhaseEndsAt - DateTime.Now).TotalSeconds));

        /// <summary>방 안 사람들에게만 TCP 로 보내기</summary>
        public void Broadcast(object packet)
        {
            foreach (var m in Members)
                _ = m.SendAsync(packet);
        }

        /// <summary>지금 방 상태를 패킷으로</summary>
        public RoomInfoPacket Info(string message = "") => new RoomInfoPacket
        {
            RoomId  = Id,
            Code    = Code,
            Status  = StatusText,
            Members = MemberNames,
            Seconds = State == RoomState.Waiting ? 0 : RemainSeconds,
            Message = message,
        };

        public override string ToString()
            => IsPrivate ? $"방 {Id}(코드 {Code})" : $"방 {Id}";
    }
}
