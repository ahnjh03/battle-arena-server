using System;
using System.Threading.Channels;
using System.Threading.Tasks;
using StackExchange.Redis;

namespace BattleArenaServer
{
    /// <summary>
    /// ═══════════════════════════════════════════════
    ///  [기말] 방 정보 · 초대 코드 — Redis
    ///
    ///  팀 DB 설계(22220486 - 안정현.txt)에서 rooms · room_members 는 Redis 에 두기로 했습니다.
    ///  방은 몇 분 살다 사라지는 데이터라 MySQL 에 남길 필요가 없고,
    ///  "코드 ABCD 방이 몇 번이지?" 를 빨리 찾는 것이 중요하기 때문입니다.
    ///
    ///  ── 키 모양 ──
    ///
    ///    room:{방번호}       Hash   code · type · status · members · updated
    ///    invite:{코드}       String 방번호                         (TTL 30분)
    ///    rooms:open          Set    지금 열려 있는 방 번호
    ///
    ///  ── 원본은 서버 메모리 ──
    ///
    ///    게임 판정에 쓰는 진짜 방은 GameLoop 의 Room 객체입니다.
    ///    Redis 는 "다른 곳에서도 볼 수 있는 사본" 입니다. (9주차 랭킹과 같은 생각)
    ///    · 쓰기는 기다리지 않습니다(fire-and-forget). 틱 안에서 부르기 때문입니다.
    ///    · Redis 가 꺼져 있어도 게임은 됩니다. 초대 코드는 메모리에서 찾습니다.
    ///
    ///  ── redis-cli 로 확인 ──
    ///
    ///    SMEMBERS rooms:open
    ///    HGETALL room:3
    ///    GET invite:ABCD
    ///    TTL invite:ABCD
    /// ═══════════════════════════════════════════════
    /// </summary>
    public static class RoomCache
    {
        /// <summary>초대 코드가 살아 있는 시간</summary>
        private static readonly TimeSpan INVITE_TTL = TimeSpan.FromMinutes(30);

        private static string RoomKey(int id)      => $"room:{id}";
        private static string InviteKey(string code) => $"invite:{code}";
        private const string OPEN_SET = "rooms:open";

        // ═══════════════════════════════════════
        // 쓰기 순서 지키기
        //
        //   틱 안에서는 기다릴 수 없어서 Redis 쓰기를 뒤로 넘깁니다.
        //   그런데 Task.Run 으로 하나씩 따로 띄우면 순서가 섞일 수 있습니다.
        //     "방 저장" → "방 삭제" 순서로 넘겼는데 삭제가 먼저 끝나면
        //     지워진 방이 Redis 에 다시 살아납니다.
        //   그래서 8주차 SaveQueue 처럼 줄(Channel) 하나에 세우고
        //   작업자 하나가 차례대로 처리합니다.
        // ═══════════════════════════════════════
        private static readonly Channel<Func<IDatabase, Task>> _jobs =
            Channel.CreateUnbounded<Func<IDatabase, Task>>(new UnboundedChannelOptions { SingleReader = true });

        private static int _workerStarted;

        private static void Enqueue(Func<IDatabase, Task> job)
        {
            if (System.Threading.Interlocked.Exchange(ref _workerStarted, 1) == 0)
                _ = Task.Run(WorkerAsync);

            _jobs.Writer.TryWrite(job);
        }

        private static async Task WorkerAsync()
        {
            await foreach (var job in _jobs.Reader.ReadAllAsync())
            {
                if (!RedisCache.IsAvailable) continue;
                try
                {
                    await job(RedisCache.Db0);
                }
                catch (Exception ex)
                {
                    // ★ 예외가 밖으로 새면 작업자가 죽습니다 (8주차 SaveQueue 와 같은 이유)
                    Console.WriteLine($"[Redis] 방 정보 쓰기 실패 (게임은 계속) : {ex.GetType().Name}");
                }
            }
        }

        /// <summary>
        /// 방 상태를 Redis 에 적기 — 틱 안에서 부르므로 기다리지 않습니다 (줄에 넣기만)
        /// </summary>
        public static void Save(Room room)
        {
            if (!RedisCache.IsAvailable) return;

            // 틱 루프에서 값을 먼저 꺼내 둡니다 (뒤에서 도는 작업이 Room 을 읽지 않게)
            int    id      = room.Id;
            string code    = room.Code;
            string type    = room.IsPrivate ? "private" : "quick";
            string status  = room.StatusText;
            string members = room.MemberNames;

            Enqueue(async db =>
            {
                await db.HashSetAsync(RoomKey(id), new[]
                {
                    new HashEntry("code",    code),
                    new HashEntry("type",    type),
                    new HashEntry("status",  status),
                    new HashEntry("members", members),
                    new HashEntry("updated", DateTime.Now.ToString("HH:mm:ss")),
                    });
                    await db.SetAddAsync(OPEN_SET, id);

                    if (code.Length > 0)
                        await db.StringSetAsync(InviteKey(code), id, INVITE_TTL);
            });
        }

        /// <summary>방이 없어지면 Redis 에서도 지우기</summary>
        public static void Remove(int id, string code)
        {
            if (!RedisCache.IsAvailable) return;

            Enqueue(async db =>
            {
                await db.KeyDeleteAsync(RoomKey(id));
                await db.SetRemoveAsync(OPEN_SET, id);
                if (code.Length > 0) await db.KeyDeleteAsync(InviteKey(code));
            });
        }

        /// <summary>
        /// 초대 코드 → 방 번호 (없거나 Redis 가 꺼져 있으면 null)
        ///
        /// ClientSession 의 수신 루프에서 부릅니다. 여기서는 기다려도 됩니다.
        /// </summary>
        public static async Task<int?> FindRoomIdAsync(string code)
        {
            if (code.Length == 0 || !RedisCache.IsAvailable) return null;

            try
            {
                RedisValue v = await RedisCache.Db0.StringGetAsync(InviteKey(code));
                if (v.IsNullOrEmpty) return null;
                return (int)v;
            }
            catch (Exception)
            {
                return null;      // 못 찾으면 메모리에서 찾습니다
            }
        }

        /// <summary>서버를 켤 때 지난번에 남은 방 기록 지우기 (서버가 꺼지면 방도 사라졌으므로)</summary>
        public static async Task ClearAsync()
        {
            if (!RedisCache.IsAvailable) return;

            try
            {
                IDatabase db = RedisCache.Db0;
                RedisValue[] ids = await db.SetMembersAsync(OPEN_SET);
                foreach (RedisValue id in ids)
                {
                    RedisValue code = await db.HashGetAsync(RoomKey((int)id), "code");
                    await db.KeyDeleteAsync(RoomKey((int)id));
                    if (!code.IsNullOrEmpty && code.ToString().Length > 0)
                        await db.KeyDeleteAsync(InviteKey(code.ToString()));
                }
                await db.KeyDeleteAsync(OPEN_SET);
                if (ids.Length > 0) Console.WriteLine($"[Redis] 지난번 방 기록 {ids.Length}개를 지웠습니다");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Redis] 방 기록 정리 실패 : {ex.GetType().Name}");
            }
        }
    }
}
