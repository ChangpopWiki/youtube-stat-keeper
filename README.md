# YoutubeStatKeeper

추적 대상 유튜브 영상/채널의 메타데이터와 통계를 매일 수집하여 시계열로 저장하고, REST API로 노출하는 서비스.

## 기술 스택

- .NET 10, ASP.NET Core Minimal API
- EF Core + SQLite (WAL 모드)
- YouTube Data API v3
- Docker (Alpine 기반)

## 로컬 개발

### Docker (권장)

```bash
cp .env.example .env   # 설정 채우기
docker compose up -d
```

`.env.example`에는 `COMPOSE_FILE=compose.yaml:compose.dev.yaml`이 들어 있어 개발 설정(`compose.dev.yaml`)이 자동으로 함께 적용됩니다. 프로덕션 `.env`에는 이 줄을 넣지 않으므로 같은 명령이 `compose.yaml`만 사용합니다. (Windows 셸에서 직접 compose를 실행한다면 구분자를 `;`로 쓰거나 `COMPOSE_PATH_SEPARATOR`를 지정합니다.)

소스 수정 시 `dotnet watch`가 자동 재시작합니다. API는 `http://localhost:8080`에서 접근.

### dotnet CLI 직접 실행

```bash
cd src/YoutubeStatKeeper.Service
dotnet run
```

앱 기동 시 SQLite DB가 생성되고 EF Core 마이그레이션이 적용됩니다. Development 환경에서는 `appsettings.Development.json`에 따라 레포의 `var/youtube-stat-keeper.db`를 사용합니다.

### 스키마 변경

`dotnet-ef`는 로컬 도구(`dotnet-tools.json`)로 고정되어 있습니다. 모델 변경 후 마이그레이션을 추가합니다:

```bash
dotnet tool restore
dotnet ef migrations add <이름> --project src/YoutubeStatKeeper.Core --startup-project src/YoutubeStatKeeper.Core --output-dir Data/Migrations
```

마이그레이션은 다음 기동 시 자동 적용됩니다.

### 즉시 수집 (CLI)

스케줄 대기 없이 수집을 1회 실행하고 종료합니다:

```bash
docker compose up collect-now
```

`dotnet` CLI로 직접 실행할 때는:

```bash
cd src/YoutubeStatKeeper.Service
dotnet run -- --collect-now
```

실패하거나 다른 수집이 실행 중이면 종료 코드 1로 끝납니다. 프로덕션 컨테이너에서는 전용 서비스 없이 `docker compose run --rm youtube-stat-keeper --collect-now`로 실행합니다.

오늘 이미 성공한 수집이 있어도 다시 수집합니다. 수집에 성공하면 이번 실행이 갱신하지 않은 오늘자 통계 행만 정리하고, 실패하면 오늘자 데이터는 그대로 둡니다. 모든 실행(성공·실패)은 `collection_runs` 테이블에 기록됩니다.

## 설정

| 키 | 설명 | 기본값 |
|----|------|--------|
| `YouTube:ApiKey` | YouTube Data API 키 | (필수) |
| `VideoSource:Type` | 소스 종류: `cargo` \| `text` | (필수) |
| `VideoSource:Url` | 추적할 video_id 목록을 반환하는 HTTP 엔드포인트 | (필수) |
| `Collection:TimeKst` | 일일 수집 시각 (KST, `HH:mm` 형식) | `"00:00"` |
| `Collection:RetryInterval` | 실패 후 같은 날 재시도 간격 | `"01:00:00"` |
| `Collection:MaxRunsPerDay` | 하루 최대 자동 실행 횟수 | `4` |
| `Collection:SourceShrinkThreshold` | 직전 성공 대비 소스 ID 수·반환 영상 수가 이 비율 미만이면 수집 중단 | `0.5` |
| `ConnectionStrings:Default` | SQLite 연결 문자열 | `"Data Source=data/youtube-stat-keeper.db"` |

### VideoSource 동작

- `cargo`: MediaWiki `action=cargoquery` URL. `fields=`의 첫 필드에서 ID를 읽고, 빈 페이지가 나올 때까지 `offset`으로 페이징한다. `order_by`가 없으면 그 필드로 정렬을 지정한다. 응답에 `error`가 있으면 실패로 처리한다.
- `text`: 본문을 `,`, 줄바꿈으로 split하여 videoId 목록으로 사용.
- 두 경우 모두 중복을 제거하고 형식(11자 `[A-Za-z0-9_-]`)이 맞지 않는 항목은 경고 후 제외한다.

### 소스 이상 가드

소스 ID가 0개이거나, 직전 성공 수집 대비 소스 ID 수 또는 API가 반환한 영상 수가 `SourceShrinkThreshold` 미만으로 줄면 수집을 반영하지 않고 중단(`Aborted`)한다. 의도적으로 추적 목록을 크게 줄였다면 다음으로 1회 반영한다:

```bash
dotnet run -- --collect-now --allow-shrink
```

## Docker Compose 배포

프로덕션:
```bash
docker compose up -d
```

### 멀티아치 빌드

```bash
docker buildx build --platform linux/amd64,linux/arm64 -t youtube-stat-keeper .
```

빌드 스테이지가 빌드 호스트에서 크로스 컴파일하므로 QEMU 없이 빌드됩니다. 컨테이너는 UID/GID 1000으로 실행되며, 마운트하는 데이터 디렉터리(`var/`)의 소유자를 이에 맞춥니다. 다른 값이 필요하면:

```bash
docker buildx build --build-arg RUNTIME_UID=1001 --build-arg RUNTIME_GID=1001 -t youtube-stat-keeper .
```

### 패키지 버전

패키지 버전은 `Directory.Packages.props`(Central Package Management)에서만 관리합니다. csproj에는 버전을 적지 않습니다.

## API 엔드포인트

| 엔드포인트 | 설명 |
|-----------|------|
| `GET /videos/{videoId}` | 영상 현재 상태 (정적 + 최신 통계) |
| `GET /videos/{videoId}/history?from=&to=` | 일별 통계 시계열 |
| `GET /videos/{videoId}/metadata-history` | 정적 필드 변경 이력 |
| `GET /videos/{videoId}/status-history` | 수집 상태 전이 이력 |
| `GET /channels/{channelId}` | 채널 현재 상태 |
| `GET /channels/{channelId}/history?from=&to=` | 채널 일별 통계 시계열 |
| `GET /channels/{channelId}/metadata-history` | 채널 정적 필드 변경 이력 |
| `GET /channels/{channelId}/status-history` | 채널 수집 상태 전이 이력 |
| `GET /collection-runs?limit=` | 최근 수집 실행 기록 (기본 30, 최대 365) |
| `GET /health` | 마지막 성공 수집이 스케줄을 따라오고 있으면 200, 아니면 503 |

- `from`, `to` 파라미터는 `yyyy-MM-dd` 형식 (선택).
- 시각(`publishedAt`, `startedAt` 등)은 UTC(ISO 8601, `Z`), 날짜(`snapshotDate`, `recordedDate`)는 KST 기준.
- 수집 상태 `status`: `Available` | `Unavailable` | `Untracked`.
- 이력·통계 항목의 `runId`는 `/collection-runs`의 `id`와 대응한다.

## 프로젝트 구조

```
src/
├── YoutubeStatKeeper.Core/       # 도메인 로직
│   ├── Models/                   # EF Core 엔티티
│   ├── Data/                     # AppDbContext
│   ├── YouTube/                  # YouTube API 클라이언트
│   └── VideoSource/              # Video ID Source
└── YoutubeStatKeeper.Service/    # ASP.NET Core 앱
    ├── Endpoints/                # Minimal API 엔드포인트
    └── Workers/                  # BackgroundService + 스케줄
        └── Collection/           # 수집 오케스트레이션 (upserter, 재시도, 요약 로그)
```

## 동작 방식

1. `BackgroundService`가 설정된 시각(KST) 이후, 오늘 성공한 수집이 없으면 수집을 시작 (실패 시 `RetryInterval` 간격으로 하루 `MaxRunsPerDay`회까지 재시도)
2. **Fetch**: Video ID Source에서 추적 대상 ID 목록을 조회하고 YouTube API로 영상/채널 데이터 수집 (50개 단위 배치)
3. **Apply**: 수집 결과를 단일 트랜잭션으로 반영 — 정적 필드 변경 시 metadata_history에 스냅샷 append, 통계는 `videos`/`channels` 갱신 + `*_stats_daily`에 일별 기록
4. 모든 실행은 `collection_runs`에 기록 (동시에 하나만 실행 가능)
5. 비공개/삭제된 영상은 `status=Unavailable`, 소스에서 빠진 영상은 `status=Untracked` 처리, 기존 데이터 유지
