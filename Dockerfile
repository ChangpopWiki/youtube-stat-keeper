# 빌드 스테이지는 빌드 호스트 플랫폼에서 실행하고 대상 아키텍처로 크로스 컴파일한다.
# 런타임 스테이지에는 RUN이 없어 멀티아치 빌드에 QEMU가 필요 없다.
# 빌드 입력은 COPY로 명시한다. BuildKit은 COPY가 참조하는 파일만 전송하므로 .dockerignore를 두지 않는다.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src

# 프로젝트 정의만 먼저 복사해 restore 레이어를 소스 변경과 분리한다.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/YoutubeStatKeeper.Core/YoutubeStatKeeper.Core.csproj src/YoutubeStatKeeper.Core/
COPY src/YoutubeStatKeeper.Service/YoutubeStatKeeper.Service.csproj src/YoutubeStatKeeper.Service/
# 런타임 이미지가 Alpine이므로 musl RID로 복원한다(SQLite 네이티브 라이브러리가 RID별로 다르다).
RUN dotnet restore src/YoutubeStatKeeper.Service --os linux-musl -a $TARGETARCH

COPY src/ src/
RUN dotnet publish src/YoutubeStatKeeper.Service -c Release --os linux-musl -a $TARGETARCH \
        --self-contained false --no-restore -o /out/app \
    && mkdir -p /out/data

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine
# 데이터 볼륨 소유자. 배포 환경의 var/ 소유자와 맞춘다(--build-arg 또는 compose의 user:로 변경).
ARG RUNTIME_UID=1000
ARG RUNTIME_GID=1000
WORKDIR /app
COPY --from=build /out/app .
COPY --from=build --chown=$RUNTIME_UID:$RUNTIME_GID /out/data /app/data
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true
USER $RUNTIME_UID:$RUNTIME_GID
VOLUME /app/data
ENTRYPOINT ["dotnet", "YoutubeStatKeeper.Service.dll"]
