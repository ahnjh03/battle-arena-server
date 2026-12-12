# battle-arena-server

GitHub 주소 : https://github.com/ahnjh03/battle-arena-server/tree/main

팀원 : 전누리, 이시은, 안정현 (22220486)

## 배틀 아레나 — 게임 설명

| 항목 | 내용 |
|---|---|
| 장르 | 실시간 대전 · 캐주얼 |
| 인원 | 한 방에 2명 (빠른 매칭 또는 초대 코드 방) |
| 시간 | 한 판 60초 (시작 전 3초 카운트다운) |
| 규칙 | 맵에 나오는 아이템을 모아 점수가 높은 사람이 승리. 코인 +1, 보석 +5 |
| 자석 (1회성 아이템) | 10초마다 맵에 하나 생김. 주우면 5초 동안 들고 있을 수 있음. **E** 로 쓰면 점수 -2, 3초 동안 주위 2칸의 아이템을 전부 빨아들임. 5초 동안 안 쓰고 버티면 +3 |
| 달리기 | **Shift** 를 누르고 움직이면 두 배 속도. 스태미나(최대 150)를 쓰고, 달리는 동안에는 회복되지 않음 |

### 조작 키

| 키 | 하는 일 |
|---|---|
| WASD / 방향키 | 8방향 이동 |
| Shift | 달리기 (스태미나 사용) |
| E | 들고 있는 자석 쓰기 |
| Tab | 랭킹 창 열기 · 닫기 |
| 1 / 2 / 3 (로비) | 빠른 매칭 / 방 만들기(초대 코드 생성) / 초대 코드 입력(4글자 + Enter) |
| L (대기 중) | 로비로 돌아가기 |
| Y / N (결과 화면) | 한 판 더 (15초 안에 둘 다 Y) / 나가기 |
| R | 서버에 다시 접속 |
| P | 클라이언트 예측 켜기 · 끄기 (수업 확인용) |
| ESC | 랭킹 창 닫기, 그 다음은 종료 |

### 게임에서 벌어지는 일 — 서버가 하는 일

| 게임에서 | 서버가 하는 일 |
|---|---|
| 게임을 켰다 | TCP 로그인(닉네임) → MySQL `players` 에서 계정을 찾거나 만듦 → 로비 |
| 친구랑 같이 하고 싶다 | 방 만들기 → 4글자 초대 코드 생성(Redis `invite:`) → 친구가 코드 입력으로 참가 |
| 모르는 사람과 하고 싶다 | 빠른 매칭 → 열린 방(Redis `rooms:open`)에 넣거나 새 방 |
| 캐릭터를 움직였다 | UDP 로 입력만 받고, 걸음 간격 · 달리기 · 스태미나를 서버 틱 루프(30fps)에서 판정 |
| 아이템을 먹었다 | 줍기 · 자석 범위 · 점수를 서버가 판정, MongoDB `item_pickups` 에 기록 |
| 게임이 끝났다 | 결과 화면 → MySQL 에 판 결과 저장(트랜잭션, 저장 큐) · Redis 랭킹 갱신 · MongoDB 판 로그 → 한 판 더(Y) 또는 나가기(N) |
| 다시 접속했다 | R 키로 같은 서버에 다시 로그인 → 로비로 돌아감. 판 도중 나가면 상대에게 알림 |

> 기획 단계의 "점프", "게임 도중 종료 시 다른 서버로 재매칭", "오래 접속 안 하면 다시 로그인"은 이번 제출 범위에서 뺐습니다. (서버 1대 구성)

## 실행 방법

필요한 것 : Windows, [.NET 8](https://dotnet.microsoft.com/download/dotnet/8.0) (서버 실행용 Runtime, 빌드하려면 SDK), MySQL 8, Redis, MongoDB — 모두 localhost 기본 포트

| DB | 주소 |
|---|---|
| MySQL | localhost:3306 |
| Redis | 127.0.0.1:6379 |
| MongoDB | 127.0.0.1:27017 |

1. **DB 켜기** — MySQL · Redis · MongoDB 서비스를 켭니다.
2. **DB 만들기** — MySQL Workbench 에서 root 로 `sql/schema.sql` 을 열어 전체 실행합니다. (`Database/00_setup.sql` 과 내용이 같은 파일입니다) DB `battlearena_game`, 테이블, 샘플 데이터, 서버 전용 계정 `ba_server`(비밀번호 `ba-server-2026`)가 만들어집니다. Redis · MongoDB 는 따로 만들 것이 없습니다(서버가 처음 쓸 때 생김).
3. **서버 실행** — `BattleArenaServer/bin/Debug/net8.0/BattleArenaServer.exe` 를 실행합니다. (또는 `BattleArena.sln` 을 Visual Studio 로 열고 BattleArenaServer 를 시작 프로젝트로 실행)
   - 접속 설정은 같은 폴더의 `dbsettings.json` 에 있습니다. zip 에는 들어 있고 GitHub 에는 없습니다. GitHub 에서 받았다면 `BattleArenaServer/dbsettings.sample.json` 을 `dbsettings.json` 으로 복사하고 비밀번호를 `ba-server-2026` 으로 적은 뒤 빌드하세요.
   - 콘솔에 `[게임] 기말 빌드 —` 와 MySQL · Redis · MongoDB 연결 줄이 나오면 준비 끝입니다. TCP 7777(로그인 · 채팅), UDP 7778(이동)을 씁니다.
4. **클라이언트 2개 실행** — `Client/12/BattleArena.exe` 를 **두 번** 실행합니다. 창 모드로 뜨고, 실행할 때마다 닉네임이 `Player123` 처럼 새로 정해집니다. (닉네임을 정하려면 `BattleArena.exe -nick 홍길동`)
5. **플레이** — 두 창 모두 로비에서 **1**(빠른 매칭)을 누르면 같은 방에 들어가 3초 뒤 판이 시작됩니다. 초대 코드로 하려면 한쪽은 **2**, 다른 쪽은 **3** 을 누르고 화면에 나온 코드를 입력합니다.
   - 한 PC 에서 창 두 개를 번갈아 조작할 때는 창을 클릭해 고른 뒤 키를 누릅니다(뒤에 있는 창도 계속 동작함).
   - 상대 대신 콘솔 테스트 클라이언트를 쓸 수도 있습니다 : `TestClient/bin/Debug/net8.0/TestClient.exe` 실행 → 닉네임 입력(그냥 Enter 도 됨) → 로그인하면 자동으로 빠른 매칭에 들어갑니다. Unity 클라이언트 하나에서 1 을 누르면 둘이 만납니다. TestClient 는 WASD 로 움직입니다
6. **결과 확인** — 판이 끝나면 결과 화면과 랭킹 창(Tab)이 뜹니다. 서버 콘솔에서 `rank`(Redis 랭킹), `rankdb`(MySQL 랭킹), `log 닉네임`(MongoDB 최근 판), `replay 판번호`(판 다시 보기), `who`(접속자) 명령으로 DB 에 저장된 것을 볼 수 있습니다.

### 폴더 구성

| 경로 | 내용 |
|---|---|
| `BattleArena.sln` | 전체 솔루션 (서버 + 테스트 클라이언트 + 주차별 실습) |
| `BattleArenaServer/` | 게임 서버 (C# .NET 8) — `bin/Debug/net8.0/` 에 실행 파일 |
| `Client/` | Unity 6 클라이언트 프로젝트 (Unity 6000.3.25f1, 원래 이름 BattleArenaClient_v5) — `12/BattleArena.exe` 가 빌드된 실행 파일 |
| `TestClient/` | 콘솔 테스트 클라이언트 (혼자 테스트할 때 상대 역할) |
| `CheatClient/` | 치팅 방어 시연용 클라이언트 (속도핵 · SQL 인젝션 등) |
| `SqlLab/`, `RedisLab/`, `MongoLab/` | 주차별 DB 실습 |
| `sql/schema.sql` | MySQL DB · 테이블 · 샘플 데이터 · 서버 계정 만드는 SQL (`Database/00_setup.sql` 과 같음) |
| `Database/` | 수업 때 쓰던 SQL 모음 (`00_setup.sql` 설치, `01_check.sql` 확인, `02`·`03` 벤치마크) |
| `prompts.md` | AI 사용 프롬프트 |

#### 공지의 압축 파일 구성 예시와 대응

| 공지 예시 | 이 프로젝트 |
|---|---|
| `README.md` | `README.md` |
| `prompts.md` | `prompts.md` |
| `MyGame.sln` | `BattleArena.sln` |
| `GameServer/` (서버 프로젝트) | `BattleArenaServer/` |
| `GameServer/dbsettings.json` (localhost 설정) | `BattleArenaServer/dbsettings.json` (실행 파일 옆 `bin/Debug/net8.0/dbsettings.json` 에도 들어 있음) |
| `Client/` (실행 파일 또는 프로젝트) | `Client/` (Unity 프로젝트), 실행 파일은 `Client/12/BattleArena.exe` |
| `sql/schema.sql` | `sql/schema.sql` |

## DB 구성과 실행 순서

| DB | 이름 / 주소 | 무엇을 저장하나 |
|---|---|---|
| MySQL | `battlearena_game` · localhost:3306 | `players`, `matches`, `match_results`(승패 `is_winner` · 한 판 더 `wants_rematch` · 자석 사용/버팀), 기획 데이터 `item_types` · `maps` · `game_tips` |
| Redis | 127.0.0.1:6379 | 랭킹(Sorted Set), 방 `room:` · 초대 코드 `invite:` · 열린 방 `rooms:open` |
| MongoDB | `battlearena` · 127.0.0.1:27017 | `match_logs`(판 로그) · `login_logs`(로그인 기록) · `item_pickups`(아이템 획득·사용) |

실행 순서는 아래 "실행 방법"을 따라 주세요.

서버가 시작할 때 `item_types`(아이템 점수 · 자석 시간) · `maps` · `game_tips` 를 한 번 읽어 둡니다. 팁은 판 시작 전 카운트다운에 채팅으로 나옵니다.


## 게임 안에서 랭킹 보기

- **Tab** 키로 오른쪽 랭킹 창을 열고 닫습니다 (로비 · 대기 · 결과 화면 어디서나, ESC 로도 닫힘)
- 판이 끝나면 결과 화면이 뜨고 1.5초 뒤 랭킹 창이 자동으로 열립니다 (방금 판이 반영된 순위)
- 보여 주는 것 : 최고 점수 TOP 10, 내 순위 · 내 최고 점수, 랭킹 인원
- 흐름 : 클라이언트 `{ Type 9 }` (RANK_REQ) → 서버가 Redis Sorted Set `ba:rank:best` 에서 `ZREVRANGE 0 9` · `ZREVRANK` · `ZSCORE` · `ZCARD` → `{ Type 51 }` (RANK_LIST) 로 요청한 사람에게만 답함
- 순위는 서버가 정하고 클라이언트는 그리기만 합니다 (서버 권위). Redis 가 꺼져 있으면 MySQL `players` 에서 TOP 10 을 읽습니다. 0.5초 안에 다시 요청하면 무시합니다(도배 방어)

## 강의에서 배운 내용 — 어디에 썼나

| No. | 배운 내용 | 배틀 아레나에서 | 코드 위치 |
|---|---|---|---|
| 1 | TCP 서버 · 길이 머리말 패킷 · async 다중 접속 | 로그인, 채팅, 로비(빠른 매칭 · 초대 코드), 판 시작/결과, 아이템 획득·사용 알림, 한 판 더 | `BattleArenaServer/GameServer.cs`(접속 받기), `ClientSession.cs`(한 명당 async 수신 루프), `PacketHelper.cs`(4바이트 길이 머리말 + JSON), `Packets.cs` |
| 2 | UDP 위치 동기화 · 보간 | WASD 이동과 Shift 달리기를 UDP `MOVE`로 보내고, 서버가 30fps로 `STATE`(위치 · 스태미나) · `ITEMS`를 보냄. 상대 캐릭터는 보간으로 부드럽게 이동 | `BattleArenaServer/UdpServer.cs`, 클라이언트 `Client/Assets/Scripts/UdpNetworkClient.cs`, `GameManager.cs`(InterpolateRemotes) |
| 3 | 서버 권위 · 틱 루프 · 치팅 방어 · 클라 예측 | 이동 거리 · 걸음 간격 · 스태미나 · 아이템 줍기 · 자석 범위 · 점수를 모두 서버 틱 루프에서 판정. 클라이언트는 Shift를 눌렀는지만 보냄(스태미나 핵 방지). 입력 버퍼 상한 · 시퀀스 검사로 속도핵 방어. 내 캐릭터는 예측 후 AckSeq로 보정 | `BattleArenaServer/GameLoop.cs`(IntakeInputs · StepPlayers), `GameLoop.Rooms.cs`(방 진행 · CheckPickups · UseItem), 클라이언트 `GameManager.cs`(HandleInput 예측 · 보정) |
| 4 | MySQL 설계 · C# 연동 · 트랜잭션 · 저장 큐 | 계정(players), 판 결과(matches · match_results, 승패 · 한 판 더), 랭크 포인트. 판 저장은 한 트랜잭션, 틱이 멈추지 않게 저장 큐에서 처리. 아이템 점수 · 자석 시간 · 맵 · 팁은 item_types · maps · game_tips에서 읽음 | `sql/schema.sql`, `BattleArenaServer/Db/PlayerRepository.cs`, `Db/MatchRepository.cs`(트랜잭션 · wants_rematch), `Db/SaveQueue.cs`, `Db/GameData.cs` |
| 5 | Redis — 랭킹(Sorted Set) · 캐시 | 최고 점수 순위표 — 게임 안 랭킹 창(로비 · 결과 화면에서 Tab, TOP 10 + 내 순위), 로그인 인사말 · 판 끝 순위 알림 · 서버 `rank` 명령. 방 정보 · 초대 코드 · 열린 방 목록 캐시 | `BattleArenaServer/Cache/RankingCache.cs`, `ClientSession.cs`(SendRankingAsync), `Cache/RoomCache.cs`, `Cache/RedisCache.cs`, 클라이언트 `GameManager.cs`(ShowRanking) |
| 6 | MongoDB — 판 로그 · 문서 저장 | 판마다 사건(획득 · 자석 사용 · 버팀 · 선두 변경) 문서, 로그인 기록, 아이템 획득·사용 기록. 서버 콘솔 `log 닉네임`(최근 판) · `replay 판번호`(다시 보기) | `BattleArenaServer/Mongo/MatchLog.cs`, `Mongo/MatchLogRepository.cs`, `Mongo/ActivityLog.cs`(login_logs · item_pickups), `GameServer.cs`(log · replay 명령) |
