using UnityEngine;

namespace BattleArena
{
    public enum ItemType
    {
        Coin   = 0,   // 1점
        Gem    = 1,   // 5점

        // ── 기말 : 1회성 아이템 (주우면 5초 동안 들고 있음 · 쓰면 -2점 · 안 쓰면 +3점) ──
        Magnet = 2,   // E  3초 동안 주위 2칸 안의 아이템을 전부 먹기
    }

    /// <summary>아이템 종류별 이름 · 색 · 키 (기말)</summary>
    public static class ItemInfo
    {
        public static bool IsSpecial(int kind) => kind == (int)ItemType.Magnet;

        public static string Name(int kind)
        {
            switch (kind)
            {
                case (int)ItemType.Coin:   return "코인";
                case (int)ItemType.Gem:    return "보석";
                case (int)ItemType.Magnet: return "자석";
                default:                   return "?";
            }
        }

        public static string Key(int kind)
        {
            switch (kind)
            {
                case (int)ItemType.Magnet: return "E";
                default:                   return "";
            }
        }

        public static Color ColorOf(int kind)
        {
            switch (kind)
            {
                case (int)ItemType.Gem:    return GameConfig.ColorGem;
                case (int)ItemType.Magnet: return GameConfig.ColorMagnet;
                default:                   return GameConfig.ColorCoin;
            }
        }

        public static float SizeOf(int kind)
        {
            if (kind == (int)ItemType.Gem) return 0.55f;
            if (IsSpecial(kind))           return 0.6f;
            return 0.4f;
        }
    }

    /// <summary>
    /// 맵에 놓인 아이템 하나
    ///
    /// [2주차 안내]
    /// 지금은 클라이언트가 아이템을 만들고 획득 판정도 합니다.
    /// 나중에는 서버가 만들고, 서버가 판정합니다.
    /// (클라이언트가 판정하면 치팅이 가능하기 때문)
    /// </summary>
    public class ItemState
    {
        public int      ItemId { get; set; }
        public int      X      { get; set; }
        public int      Y      { get; set; }
        public ItemType Type   { get; set; }

        public int Score
        {
            get { return Type == ItemType.Gem ? GameConfig.SCORE_GEM : GameConfig.SCORE_COIN; }
        }

        public Color Color
        {
            get { return Type == ItemType.Gem ? GameConfig.ColorGem : GameConfig.ColorCoin; }
        }

        public float Size
        {
            get { return Type == ItemType.Gem ? 0.55f : 0.4f; }
        }

        public Vector3 WorldPosition
        {
            get { return PlayerState.GridToWorld(X, Y); }
        }
    }
}
