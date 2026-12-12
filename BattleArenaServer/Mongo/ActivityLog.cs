using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace BattleArenaServer
{
    /// <summary>
    /// [기말 2단계] login_logs — 로그인 한 번 = 문서 하나
    ///   팀 DB 배치 : 자주 쌓이고 나중에 모아 보기만 하는 기록 → MongoDB
    /// </summary>
    [BsonIgnoreExtraElements]
    public class LoginLog
    {
        [BsonId]                    public ObjectId Id       { get; set; }
        [BsonElement("player_id")]  public int      PlayerId { get; set; }   // players.id (손님 0)
        [BsonElement("nickname")]   public string   Nickname { get; set; } = "";
        [BsonElement("ip")]         public string   Ip       { get; set; } = "";
        [BsonElement("logged_at")]  public DateTime LoggedAt { get; set; }
    }

    /// <summary>
    /// [기말 2단계] item_pickups — 아이템을 주운 일 하나 = 문서 하나 (ERD item_pickups)
    ///
    ///   1회성 아이템 규칙 : used_at 이 있으면 "썼다"(점수 -2) · 없으면 "버텼다"(+3)
    ///   코인 · 보석은 주운 순간 점수라 used_at 이 없습니다.
    /// </summary>
    [BsonIgnoreExtraElements]
    public class ItemPickupLog
    {
        [BsonId]                         public ObjectId  Id        { get; set; }
        [BsonElement("match_id")]        public long      MatchId   { get; set; }
        [BsonElement("nickname")]        public string    Nickname  { get; set; } = "";
        [BsonElement("item_type_id")]    public int       ItemType  { get; set; }   // item_types.id
        [BsonElement("item")]            public string    Item      { get; set; } = "";
        [BsonElement("picked_t")]        public double    PickedT   { get; set; }   // 판 시작부터 몇 초
        [BsonElement("used_t"), BsonIgnoreIfNull] public double? UsedT { get; set; }
        [BsonElement("result"), BsonIgnoreIfNull] public string? Result { get; set; } // use · keep · (판 끝까지 들고 있음 = null)
        [BsonElement("x")]               public int       X         { get; set; }
        [BsonElement("y")]               public int       Y         { get; set; }
    }

    public static class ActivityLogRepository
    {
        /// <summary>로그인 기록 — 실패해도 로그인은 계속됩니다</summary>
        public static async Task InsertLoginAsync(int playerId, string nickname, string ip)
        {
            if (!MongoStore.IsAvailable) return;
            try
            {
                await MongoStore.LoginLogs.InsertOneAsync(new LoginLog
                {
                    PlayerId = playerId, Nickname = nickname, Ip = ip, LoggedAt = DateTime.UtcNow,
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[로그] login_logs 저장 실패 : {ex.GetType().Name}");
            }
        }

        /// <summary>
        /// 판 사건(pickup · use · keep)에서 item_pickups 문서를 만듭니다.
        ///   자석을 주우면 한 줄을 열고, 같은 사람이 쓰거나(use) 버티면(keep) 그 줄을 닫습니다.
        /// </summary>
        public static List<ItemPickupLog> BuildPickups(MatchRecord m, long matchId)
        {
            var list = new List<ItemPickupLog>();
            var open = new Dictionary<string, ItemPickupLog>();   // 닉네임|아이템 → 아직 안 닫힌 자석

            foreach (RoundEvent e in m.Events)
            {
                if (e.Item == null) continue;
                string key = $"{e.Who}|{e.Item}";

                if (e.Type == "pickup")
                {
                    var p = new ItemPickupLog
                    {
                        MatchId = matchId, Nickname = e.Who, Item = e.Item,
                        ItemType = ItemKind.FromCode(e.Item), PickedT = e.T, X = e.X ?? 0, Y = e.Y ?? 0,
                    };
                    list.Add(p);
                    if (ItemKind.IsSpecial(p.ItemType)) open[key] = p;
                }
                else if ((e.Type == "use" || e.Type == "keep") && open.TryGetValue(key, out var held))
                {
                    held.UsedT  = e.Type == "use" ? e.T : null;
                    held.Result = e.Type;
                    open.Remove(key);
                }
            }
            return list;
        }

        public static async Task<int> InsertPickupsAsync(MatchRecord m, long matchId)
        {
            List<ItemPickupLog> list = BuildPickups(m, matchId);
            if (list.Count == 0) return 0;
            await MongoStore.ItemPickups.InsertManyAsync(list);
            return list.Count;
        }
    }
}
