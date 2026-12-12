# battle-arena-server

GitHub 주소 : https://github.com/ahnjh03/battle-arena-server/tree/main

팀원 이름
-전누리, 이시은, 안정현 


배틀 아레나

장르: 실시간대전-캐주얼
인원: 한 방에 2명
시간: 한 판 60초
규칙: 아이템(점수)들을 모아서 많이 모은 사람이 승리
조작: 방향키 이동만, wasd



게임에서 벌어지는 일			서버가 해야 할 일

게임을 켰다						로그인이 필요 -> 튜토리얼 -> 빠른 게임참가, 사설 게임 만들기 		

친구랑 같이 하고 싶다			방 만들기 -> 초대 코드 생성 후 로비창  

캐릭터를 움직였다				wasd, 방향키로 8방향 움직임 -> shitf(달리기),  wasd에 가까운 키(F)에 일회성 아이템 사용    

아이템을 먹었다					일회성 아이템을 먹었을 때 이 아이템이 제한된 시간을 가짐(5초) -> 일회성 아이템을 사용하면 점수가 줄고, 사용하지 않으면 점수가 늘어난다 		

게임이 끝났다					결과가 화면이 나타남 -> 이 사람과 다시 게임을 할 것 인가, 나갈 것인가  
	
다시  접속했다					1. (게임 내에서 종료했을 때) 기존에 들어간 서버의 다른 서버로 매칭이 됨 
								2. (게임 자체를 종료했을 때) 원래의 화면이 나온다 -> 장기간 앱을 접속하지 않았으면 다시 로그인이 필요  


## DB 구성과 실행 순서 (기말 2단계)

| DB | 이름 / 주소 | 무엇을 저장하나 |
|---|---|---|
| MySQL | `battlearena_game` · localhost:3306 | `players`, `matches`, `match_results`(승패 `is_winner` · 한 판 더 `wants_rematch` · 자석 사용/버팀), 기획 데이터 `item_types` · `maps` · `game_tips` |
| Redis | 127.0.0.1:6379 | 랭킹(Sorted Set), 방 `room:` · 초대 코드 `invite:` · 열린 방 `rooms:open` |
| MongoDB | `battlearena` · 127.0.0.1:27017 | `match_logs`(판 로그) · `login_logs`(로그인 기록) · `item_pickups`(아이템 획득·사용) |

1. MySQL Workbench 에서 root 로 `Database/00_setup.sql` 실행 (DB · 테이블 · 샘플 데이터 · 서버 계정 `ba_server`)
2. Redis · MongoDB 서비스 켜기
3. `BattleArenaServer/dbsettings.sample.json` 을 `dbsettings.json` 으로 복사하고 비밀번호 확인
4. 서버 실행 (`BattleArenaServer`) → Unity 클라이언트 2개 접속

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
| 2 | UDP 위치 동기화 · 보간 | WASD 이동과 Shift 달리기를 UDP `MOVE`로 보내고, 서버가 30fps로 `STATE`(위치 · 스태미나) · `ITEMS`를 보냄. 상대 캐릭터는 보간으로 부드럽게 이동 | `BattleArenaServer/UdpServer.cs`, 클라이언트 `UdpNetworkClient.cs`, `GameManager.cs`(InterpolateRemotes) |
| 3 | 서버 권위 · 틱 루프 · 치팅 방어 · 클라 예측 | 이동 거리 · 걸음 간격 · 스태미나 · 아이템 줍기 · 자석 범위 · 점수를 모두 서버 틱 루프에서 판정. 클라이언트는 Shift를 눌렀는지만 보냄(스태미나 핵 방지). 입력 버퍼 상한 · 시퀀스 검사로 속도핵 방어. 내 캐릭터는 예측 후 AckSeq로 보정 | `BattleArenaServer/GameLoop.cs`(IntakeInputs · StepPlayers), `GameLoop.Rooms.cs`(방 진행 · CheckPickups · UseItem), 클라이언트 `GameManager.cs`(HandleInput 예측 · 보정) |
| 4 | MySQL 설계 · C# 연동 · 트랜잭션 · 저장 큐 | 계정(players), 판 결과(matches · match_results, 승패 · 한 판 더), 랭크 포인트. 판 저장은 한 트랜잭션, 틱이 멈추지 않게 저장 큐에서 처리. 아이템 점수 · 자석 시간 · 맵 · 팁은 item_types · maps · game_tips에서 읽음 | `Database/00_setup.sql`, `BattleArenaServer/Db/PlayerRepository.cs`, `Db/MatchRepository.cs`(트랜잭션 · wants_rematch), `Db/SaveQueue.cs`, `Db/GameData.cs` |
| 5 | Redis — 랭킹(Sorted Set) · 캐시 | 최고 점수 순위표 — 게임 안 랭킹 창(로비 · 결과 화면에서 Tab, TOP 10 + 내 순위), 로그인 인사말 · 판 끝 순위 알림 · 서버 `rank` 명령. 방 정보 · 초대 코드 · 열린 방 목록 캐시 | `BattleArenaServer/Cache/RankingCache.cs`, `ClientSession.cs`(SendRankingAsync), `Cache/RoomCache.cs`, `Cache/RedisCache.cs`, 클라이언트 `GameManager.cs`(ShowRanking) |
| 6 | MongoDB — 판 로그 · 문서 저장 | 판마다 사건(획득 · 자석 사용 · 버팀 · 선두 변경) 문서, 로그인 기록, 아이템 획득·사용 기록. 서버 콘솔 `log 닉네임`(최근 판) · `replay 판번호`(다시 보기) | `BattleArenaServer/Mongo/MatchLog.cs`, `Mongo/MatchLogRepository.cs`, `Mongo/ActivityLog.cs`(login_logs · item_pickups), `GameServer.cs`(log · replay 명령) |
