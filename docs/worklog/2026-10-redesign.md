# 2026-10 재설계 작업

PLAN.md의 목표 설계로 현재 구현을 옮기는 작업 문서. 완료되면 이 파일은 삭제한다(git 이력에 남는다).

## 배경

첫 배포 전 코드 분석에서 나온 문제와, 그에 따른 설계 변경.

| 문제 | 영향 | 대응 (PLAN 참조) |
|---|---|---|
| 소스가 빈 목록/잘린 목록을 반환해도 그대로 진행 | 위키 API는 오류도 HTTP 200 + `{"error":...}`로 줄 수 있음 → 전 영상·채널이 Untracked로 기록되고 다음 날 일제히 Available로 복귀, 상태 이력 대량 오염 | §4 소스 이상 가드 |
| Cargo 페이징 종료를 파싱된 ID 수로 판단 | 빈 필드 행 1개, 서버 측 limit 상한만으로 첫 페이지에서 종료 → 위와 같은 대량 Untracked | §2 행 수 기준 종료 |
| Cargo `order_by` 미지정 | 현재 URL(`...&fields=Id&format=json&limit=500`)에 없음. offset 페이징 시 행 누락·중복 가능 | §2 `order_by` 지정 |
| `offset > 100_000`에서 조용히 중단 | 목록 절단 → 대량 Untracked | §2 상한 초과 시 실패 |
| 소스 종류를 URL에 `cargoquery` 포함 여부로 추론 | 암묵적 동작 | §2 `VideoSource:Type` |
| "오늘 수집했는가"를 오늘자 통계 행 존재로 추론, 성공만 `collection.log`에 기록 | 실패·누락일(9/15, 9/16 등)을 알 수 없음 | §3 `collection_runs` |
| 3회 실패 시 다음 날까지 대기 | 일시 장애로 하루 통째로 손실 | §4 같은 날 재시도 |
| 상주 서비스와 `--collect-now` 동시 실행 가능 | SQLite 쓰기 경합 | §3 `Running` 유일성 |
| 강제 재수집이 그날 통계를 덮어쓰지만 시각이 남지 않음 | 9/12는 00:00 수집 후 21:57 재수집 — 그날 값이 실제로는 21:57 기준 | §3 `run_id` |
| `is_available`/`is_tracked` 플래그 조합 4가지 vs 이력 상태 3가지 | 애매한 조합, 플래그를 맞춰 주는 보정 코드 필요 | §3 단일 `status` |
| API 호출·DB 읽기·처리가 섞여 있어 재시도가 "새 스코프로 전체 재실행" | 무거운 재시도, 테스트에 네트워크 목 필요 | §4 Fetch/Validate/Apply |
| PLAN은 청크 실패 시 "나머지 계속"이라 했으나 코드는 run 전체 실패 | 문서·구현 불일치. 코드 쪽이 올바름(건너뛰면 Unavailable 오기록) | §4에 코드 동작으로 확정 |
| `EnsureCreated` + 수동 `SchemaUpgrades` SQL | 스키마 변경이 쌓일수록 관리 부담 | §7 EF Migrations |
| 설정 기본값이 `""`라 `?? throw`가 걸리지 않음 | 키·URL 누락이 수집 시점에야 드러남 | §6 `ValidateOnStart` |
| 엔드포인트가 EF 엔티티 직접 반환 | `"video": null` 같은 내비게이션 노출 | §5 DTO |
| `contentDetails`를 요청하면서 지역 제한·연령 제한을 버림, 일부공개 구분 불가 | 되돌릴 수 없는 정보 손실 | §2 저장 필드 확장 |
| `HttpVideoIdSource` 중복 미제거, ID 형식 미검증 | 에러 페이지 본문이 ID로 들어갈 수 있음 | §2 검증 |
| Dockerfile build 스테이지가 대상 플랫폼으로 실행 | arm64 빌드가 QEMU 에뮬레이션으로 매우 느림 | §8 크로스 컴파일 |
| 런타임 root 실행 | — | §8 non-root |
| `.dockerignore` 제외 목록 방식 | `var/`(DB), `.idea/`, `graphify-out/` 등이 빌드 컨텍스트에 포함 | §8 COPY 명시, `.dockerignore` 삭제 |
| `SQLitePCLRaw.lib.e_sqlite3` 2.1.11 취약점(NU1903, GHSA-2m69-gcr7-jv3q) | — | EF 10.0.12(SQLitePCLRaw 2.1.12 의존)로 업그레이드 |
| 테스트 패키지 와일드카드 버전(`1.6*`, `5.*`) | 재현 불가 빌드 | §8 CPM |

## 단계

| 단계 | 내용 | 상태 |
|---|---|---|
| 0 | 저장소 정리: `.gitignore` 정리, `graphify-out/` 삭제, 현재 상태 첫 커밋 | 완료 |
| 1 | 스키마: EF Migrations 전환(베이스라인), `collection_runs`, 단일 `status`, `run_id`, 신규 필드. 스키마에 맞춘 최소 수정 포함 — YouTube 클라이언트 part 확장, 기존 흐름에 run 생성/완료/실패 기록, `CollectionSummaryWriter`/`collection.log`·`SchemaUpgrades` 제거, 기동 시 중단된 `Running` 정리 | 완료 |
| 2 | 수집: Fetch/Validate/Apply 파이프라인으로 재구성, 스케줄러 재작성(같은 날 재시도, `Running` 충돌 처리) | 완료 |
| 3 | 소스: `VideoSource:Type`, Cargo 페이징/`order_by`/에러 처리, ID 검증, 소스 이상 가드 | 완료 |
| 4 | 기존 데이터 이관 (아래) 후 이관 명령 삭제 | 완료 |
| 5 | 설정 검증, 응답 DTO, `/collection-runs`, `/health` | 완료 |
| 6 | Dockerfile(크로스 컴파일, restore 캐시, non-root UID/GID 1000), `.dockerignore` 삭제(COPY 명시), CPM, EF 10.0.12로 `SQLitePCLRaw` 취약점 해소 | 완료 |

각 단계에서 바뀐 동작(설정 키, CLI 옵션, 엔드포인트)은 README에 함께 반영한다. 기존 `.env`에 `VIDEO_SOURCE_TYPE=cargo` 추가 필요(3단계부터 필수). `order_by`는 소스가 자동으로 붙이므로 URL 수정은 불필요.

## 기존 데이터 이관

**결과 (2026-10-05 완료)**: 커밋 `1679b67`의 도구로 이관, 이후 커밋에서 도구 삭제. 원본은 `var/youtube-stat-keeper.legacy-20261005.db`로 보존(그 이전 `.bak` 2개는 삭제).
- 합성 run 10개(2026-09-02 ~ 09-17), 영상 803·채널 179·메타데이터 이력·일별 통계 행 수와 값 모두 일치
- 구 `video_status_history`가 비어 있었음(상태 이력 테이블이 9/12에 추가되며 기존 항목의 초기 상태 미기록) → 아래 3번 대신 추론: 첫 메타데이터 날짜에 Available, 구 이력 복사, 현재 상태와 다르면 `updated_at`(KST) 날짜에 현재 상태. 이용 불가 영상 3개는 9/09 18:48 KST 전이로 확인
- 백필: 영상 796/803, 채널 178/179. 일부공개 영상 78개 확인
- 이관 시점 소스는 923개(9/17의 약 800개에서 증가) → 다음 정규 수집에서 신규 영상 유입, 미반환 Available 영상 4개는 Unavailable 전이 예상

**원래 계획 절차**

2026-09-02부터 쌓인 개발 DB(`var/youtube-stat-keeper.db`)는 되돌릴 수 없는 통계라 보존한다. 일회성 `--import-legacy <구 DB 경로>` 명령으로 처리하고, 완료 후 명령 코드는 삭제한다.

1. 구 DB 백업 (`var/`의 기존 `.bak` 파일들은 이관 확인 후 정리)
2. 마이그레이션으로 새 DB 생성 → 구 DB를 `ATTACH`하여 테이블 복사
3. 플래그 → `status`: `is_tracked=false` → Untracked, 그 외 `is_available=false` → Unavailable, 그 외 Available
4. 구 DB의 모든 날짜(통계 snapshot_date ∪ 메타데이터·상태 이력 recorded_date)마다 합성 run 생성(`status=Succeeded`, `trigger`는 이관 전용 값 `Imported` — 이관 후에도 enum 값으로는 남겨야 함), `*_stats_daily`·`*_metadata_history`·`*_status_history`의 `run_id` 연결(새 스키마에서 모두 필수 FK)
   - `started_at`: `var/log/collection.log`에 그 날짜 기록이 있으면 **마지막** 항목 시각(그날 값을 마지막으로 덮어쓴 실행), 없으면 해당 날짜 00:00 KST
5. 신규 필드 백필: 1회 Fetch 후 신규 필드만 `videos`/`channels`와 각 항목의 **최신 metadata_history 행에 제자리 기록**
   - 일반 Apply로 처리하면 "null → 값"이 변경으로 감지되어 전 영상에 가짜 메타데이터 변경 이력이 생긴다.
   - status/run은 기록하지 않는다. 이후 첫 정규 run부터 정상 흐름.
6. 검증: 행 수 비교(테이블별), 표본 영상의 통계 시계열·상태 이력 대조

## 메모

- BuildKit 컨텍스트 전송 확인(2026-10-05): 60MB 파일이 있는 컨텍스트에서 `COPY src/`만 하면 전송량 66B — 참조되지 않는 파일은 전송되지 않음. `.dockerignore` 대신 COPY 명시로 결정.
- portable publish는 41MB(미사용 RID 22개의 네이티브 라이브러리 33MB 포함), musl RID별 publish는 9MB → RID별 크로스 컴파일 채택.

- 실제 위키 확인(2026-10-05): `limit=5000` 요청에도 500행만 반환 — 서버 측 상한 존재. 전체 924행(500 + 424), `order_by=Id` 정상 동작.
- `Imported` trigger는 PLAN §3에 설명을 추가함(DB에 영구히 남고 API로 노출되므로).
