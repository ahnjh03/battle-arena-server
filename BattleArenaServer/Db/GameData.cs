using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MySqlConnector;

namespace BattleArenaServer
{
    /// <summary>
    /// ═══════════════════════════════════════════════
    ///  [기말 2단계] 기획 데이터 — item_types · maps · game_tips
    ///
    ///  아이템 점수 · 자석 시간 · 맵 · 로딩 팁을 코드에 박지 않고 MySQL 에서 읽습니다.
    ///  기획자가 DB 값만 바꾸면 서버를 다시 빌드하지 않아도 됩니다 (재시작만).
    ///
    ///  ★ 서버 시작 때 한 번만 읽어서 메모리에 둡니다.
    ///    틱 루프 안에서 DB 를 읽으면 틱이 멈추기 때문입니다.
    ///  ★ DB 가 없으면 아래 기본값으로 돌아갑니다 (게임은 그대로 됨).
    /// ═══════════════════════════════════════════════
    /// </summary>
    public static class GameData
    {
        public class ItemType
        {
            public int    Id;            // = ItemKind 번호 (0 코인 · 1 보석 · 2 자석)
            public string Code     = "";
            public string Category = "";  // score · special
            public int    Score;
            public double DurationSec;
        }

        // ── 기본값 (DB 없을 때) — Database/00_setup.sql 의 INSERT 와 같은 값 ──
        private static readonly Dictionary<int, ItemType> _items = new Dictionary<int, ItemType>
        {
            [ItemKind.COIN]   = new ItemType { Id = ItemKind.COIN,   Code = "coin",   Category = "score",   Score = 1 },
            [ItemKind.GEM]    = new ItemType { Id = ItemKind.GEM,    Code = "gem",    Category = "score",   Score = 5 },
            [ItemKind.MAGNET] = new ItemType { Id = ItemKind.MAGNET, Code = "magnet", Category = "special", Score = 0, DurationSec = 3 },
        };

        private static readonly List<string> _tips = new List<string>
        {
            "Shift 로 달리면 빠르지만 스태미나가 줄어듭니다.",
            "자석(E)은 10초마다 나옵니다. 5초 동안 안 쓰고 버티면 +3점!",
        };

        private static readonly Random _rng = new Random();

        public static int    MapId   { get; private set; } = 1;
        public static string MapName { get; private set; } = "기본 아레나";
        public static bool   FromDb  { get; private set; }

        public static int    ScoreOf(int kind)    => _items.TryGetValue(kind, out var t) ? t.Score : 0;
        public static double DurationOf(int kind) => _items.TryGetValue(kind, out var t) ? t.DurationSec : 0;

        public static string RandomTip()
        {
            lock (_tips) return _tips.Count == 0 ? "" : _tips[_rng.Next(_tips.Count)];
        }

        /// <summary>서버 시작 때 한 번 — DB 에서 기획 데이터 읽기</summary>
        public static async Task LoadAsync()
        {
            if (!Db.IsAvailable)
            {
                Console.WriteLine("[기획] DB 없음 — 아이템 점수 · 팁은 기본값을 씁니다.");
                return;
            }

            try
            {
                await using MySqlConnection conn = await Db.OpenAsync();

                // ① 아이템 종류
                await using (var cmd = new MySqlCommand(
                    "SELECT id, code, category, score_value, duration_sec FROM item_types", conn))
                await using (var r = await cmd.ExecuteReaderAsync())
                {
                    while (await r.ReadAsync())
                    {
                        var t = new ItemType
                        {
                            Id          = r.GetInt32(0),
                            Code        = r.GetString(1),
                            Category    = r.GetString(2),
                            Score       = r.GetInt32(3),
                            DurationSec = r.GetDouble(4),
                        };
                        _items[t.Id] = t;
                    }
                }

                // ② 맵 (지금은 1개)
                await using (var cmd = new MySqlCommand("SELECT id, name FROM maps ORDER BY id LIMIT 1", conn))
                await using (var r = await cmd.ExecuteReaderAsync())
                {
                    if (await r.ReadAsync())
                    {
                        MapId   = r.GetInt32(0);
                        MapName = r.GetString(1);
                    }
                }

                // ③ 로딩 팁
                var tips = new List<string>();
                await using (var cmd = new MySqlCommand("SELECT text FROM game_tips", conn))
                await using (var r = await cmd.ExecuteReaderAsync())
                {
                    while (await r.ReadAsync()) tips.Add(r.GetString(0));
                }
                if (tips.Count > 0) lock (_tips) { _tips.Clear(); _tips.AddRange(tips); }

                FromDb = true;
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine($"[기획] item_types {_items.Count}개 · 맵 '{MapName}' · 팁 {tips.Count}개 (MySQL)");
                Console.WriteLine($"[기획] 코인 {ScoreOf(ItemKind.COIN)}점 · 보석 {ScoreOf(ItemKind.GEM)}점 · 자석 {DurationOf(ItemKind.MAGNET)}초");
                Console.ResetColor();
            }
            catch (Exception ex)
            {
                // 00_setup.sql 을 옛 버전으로 실행했으면 테이블이 없습니다 (1146)
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine($"[기획] 기획 데이터를 못 읽었습니다 — 기본값을 씁니다 : {ex.Message}");
                Console.WriteLine("       → Database/00_setup.sql 을 다시 실행하세요 (item_types · maps · game_tips).");
                Console.ResetColor();
            }
        }
    }
}
