-- ════════════════════════════════════════════════════════════
--  기말 — 배틀 아레나 DB (9주차 + 기말 2단계 : 팀 ERD 반영)
--
--  Workbench 에서 root 로 접속한 뒤, 이 파일을 처음부터 끝까지 실행하세요.
--  몇 번을 다시 실행해도 처음 상태로 돌아갑니다.
--
--  만드는 것
--    1. 데이터베이스 battlearena_game
--    2. 핵심 테이블 3개 : players, matches, match_results
--       기획 데이터 3개 : item_types, maps, game_tips      ← 기말 2단계
--       (login_logs · item_pickups 는 MongoDB, rooms · sessions 는 Redis — README 참고)
--    3. 샘플 데이터 (랭킹이 비어 보이지 않게)
--    4. 게임 서버 전용 계정 ba_server   ← root 를 쓰지 않습니다
--
--  ★ 8주차 DB 를 그대로 써도 됩니다. 이 파일을 다시 실행하면 판 기록이 지워지니
--    기록을 남기고 싶으면 아래 한 줄만 따로 실행하세요.
--      ALTER TABLE battlearena_game.players ADD INDEX idx_rank (best_score DESC, id);
-- ════════════════════════════════════════════════════════════

DROP DATABASE IF EXISTS battlearena_game;
CREATE DATABASE battlearena_game;
USE battlearena_game;


-- ── 1. 플레이어 ─────────────────────────────────────────────
--   best_score · total_score · games_played 는 랭킹 화면용으로 일부러 저장합니다.
--   판 결과를 저장할 때 같은 트랜잭션에서 함께 고칩니다.
CREATE TABLE players (
    id             INT          AUTO_INCREMENT PRIMARY KEY,
    nickname       VARCHAR(20)  NOT NULL UNIQUE,
    best_score     INT          NOT NULL DEFAULT 0,
    total_score    BIGINT       NOT NULL DEFAULT 0,
    games_played   INT          NOT NULL DEFAULT 0,
    created_at     DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    last_login_at  DATETIME     NULL,
    rank_point     INT          NOT NULL DEFAULT 0,      -- 기말 : 이기면 +10 · 지면 +2
    INDEX idx_best_score (best_score),
    -- ★ 9주차 추가 : 랭킹 쿼리 ORDER BY best_score DESC, id 전용 인덱스
    --   idx_best_score 만 있으면 정렬 방향이 섞여서(DESC · ASC) 인덱스를 못 쓰고
    --   전체를 읽어 정렬합니다 (EXPLAIN → type ALL · Using filesort).
    INDEX idx_rank (best_score DESC, id)
);


-- ── 기말 2단계 : 기획 데이터 ────────────────────────────────
--   서버가 시작할 때 한 번 읽어서 메모리에 둡니다 (GameData.cs).
--   값을 바꾸면 서버만 다시 켜면 됩니다 — 코드를 고칠 필요가 없습니다.

-- 아이템 종류 : id 는 서버 ItemKind · 클라이언트 ItemType 번호와 같아야 합니다
CREATE TABLE item_types (
    id            INT           PRIMARY KEY,
    code          VARCHAR(20)   NOT NULL UNIQUE,
    category      VARCHAR(20)   NOT NULL,              -- score(먹으면 점수) · special(1회성)
    score_value   INT           NOT NULL DEFAULT 0,
    duration_sec  FLOAT         NOT NULL DEFAULT 0     -- 1회성 아이템 효과 시간
);

CREATE TABLE maps (
    id      INT          AUTO_INCREMENT PRIMARY KEY,
    name    VARCHAR(40)  NOT NULL,
    width   INT          NOT NULL,
    height  INT          NOT NULL
);

CREATE TABLE game_tips (
    id    INT           AUTO_INCREMENT PRIMARY KEY,
    text  VARCHAR(200)  NOT NULL
);


-- ── 2. 판 ───────────────────────────────────────────────────
--   기말 : room_id (어느 방에서 · 한 판 더면 같은 방 번호) · map_id 추가
--   방은 Redis 에만 있으므로 room_id 는 FK 가 아닙니다 (서버 실행 중의 방 번호)
CREATE TABLE matches (
    id          BIGINT    AUTO_INCREMENT PRIMARY KEY,
    room_id     INT       NULL,
    map_id      INT       NOT NULL DEFAULT 1,
    started_at  DATETIME  NOT NULL,
    ended_at    DATETIME  NULL,
    INDEX idx_room (room_id),
    FOREIGN KEY (map_id) REFERENCES maps(id)
);


-- ── 3. 판 결과 (players ↔ matches 의 N:M 연결) ──────────────
CREATE TABLE match_results (
    match_id   BIGINT  NOT NULL,
    player_id  INT     NOT NULL,
    score      INT     NOT NULL,
    ranking    INT     NOT NULL,
    coins      INT     NOT NULL DEFAULT 0,
    gems       INT     NOT NULL DEFAULT 0,
    is_winner      BOOLEAN  NOT NULL DEFAULT FALSE,   -- 기말 : 1등이고 비기지 않았을 때
    wants_rematch  BOOLEAN  NOT NULL DEFAULT FALSE,   -- 기말 : 결과 화면에서 "한 판 더"
    used_items     INT      NOT NULL DEFAULT 0,       -- 기말 : 자석을 쓴 횟수 (-2점)
    kept_items     INT      NOT NULL DEFAULT 0,       -- 기말 : 자석을 안 쓰고 버틴 횟수 (+3점)
    PRIMARY KEY (match_id, player_id),
    FOREIGN KEY (match_id)  REFERENCES matches(id),
    FOREIGN KEY (player_id) REFERENCES players(id)
);


-- ── 4. 샘플 데이터 ─────────────────────────────────────────
INSERT INTO item_types (id, code, category, score_value, duration_sec) VALUES
    (0, 'coin',   'score',   1, 0),
    (1, 'gem',    'score',   5, 0),
    (2, 'magnet', 'special', 0, 3);

INSERT INTO maps (name, width, height) VALUES
    ('기본 아레나', 20, 12);

INSERT INTO game_tips (text) VALUES
    ('Shift 로 달리면 두 배 빠르지만 스태미나가 줄어듭니다. 멈추면 다시 찹니다.'),
    ('자석(E)은 10초마다 나옵니다. 쓰면 3초 동안 주위 2칸 아이템을 전부 먹고 -2점!'),
    ('자석을 5초 동안 안 쓰고 버티면 +3점. 쓸지 말지가 승부입니다.'),
    ('보석은 5점, 코인은 1점입니다.'),
    ('결과 화면에서 Y 를 누르면 같은 상대와 한 판 더!');
--   last_login_at 이 NULL 인 사람(박민수)은 가입만 하고 한 번도 안 들어온 사람입니다.
INSERT INTO players (nickname, best_score, total_score, games_played, created_at, last_login_at, rank_point) VALUES
    ('홍길동', 23, 39, 2, '2026-11-01 19:00:00', '2026-11-08 20:00:00', 20),
    ('김철수', 12, 18, 2, '2026-11-01 19:05:00', '2026-11-08 20:01:00',  4),
    ('이영희', 21, 21, 1, '2026-11-02 10:00:00', '2026-11-08 20:02:00',  2),
    ('박민수',  0,  0, 0, '2026-11-04 22:00:00', NULL,                   0),
    ('최강자', 30, 30, 1, '2026-11-05 21:00:00', '2026-11-08 21:00:00', 10);

INSERT INTO matches (started_at, ended_at) VALUES
    ('2026-11-08 20:05:00', '2026-11-08 20:06:00'),
    ('2026-11-08 20:10:00', '2026-11-08 20:11:00'),
    ('2026-11-08 21:05:00', '2026-11-08 21:06:00');

INSERT INTO match_results (match_id, player_id, score, ranking, coins, gems, is_winner, wants_rematch) VALUES
    (1, 1, 16, 1, 6, 2, TRUE,  TRUE),
    (1, 2, 12, 2, 7, 1, FALSE, TRUE),
    (2, 1, 23, 1, 8, 3, TRUE,  FALSE),
    (2, 3, 21, 2, 6, 3, FALSE, FALSE),
    (2, 2,  6, 3, 6, 0, FALSE, FALSE),
    (3, 5, 30, 1, 5, 5, TRUE,  FALSE);


-- ── 5. 게임 서버 전용 계정 ─────────────────────────────────
--   게임 서버는 root 로 접속하지 않습니다.
--   필요한 권한만 줍니다 : 읽기(SELECT) · 넣기(INSERT) · 고치기(UPDATE)
--   DELETE · DROP 은 주지 않습니다.
--   → 서버 코드가 뚫려도 테이블을 지우거나 데이터를 삭제할 수 없습니다.
DROP USER IF EXISTS 'ba_server'@'localhost';
CREATE USER 'ba_server'@'localhost' IDENTIFIED BY 'ba-server-2026';
GRANT SELECT, INSERT, UPDATE ON battlearena_game.* TO 'ba_server'@'localhost';

-- 확인
SHOW GRANTS FOR 'ba_server'@'localhost';
SELECT nickname, best_score, rank_point FROM players ORDER BY best_score DESC;
SELECT * FROM item_types;
