# The base images are pinned by digest (tag 10.0, digests read on 2026-11-24). Docker uses the digest and ignores the
# tag. To move to the current 10.0 images, run `docker buildx imagetools inspect mcr.microsoft.com/dotnet/runtime:10.0`
# and the same for sdk:10.0, and put each printed Digest here; see "Build and tag the image" in docs/hosting-unraid.md.
# Each digest is the multi-platform index (a manifest list that includes linux/amd64, linux/arm64 and linux/arm/v7),
# so one Dockerfile builds both platforms of the image. A per-platform manifest digest would pin a single architecture.
# runtime:10.0
FROM mcr.microsoft.com/dotnet/runtime:10.0@sha256:0a0e20d12b84b081fb737fddb92d8d205edce9ac2dc62796d2aab30f03804498 AS base
WORKDIR /app

# sdk:10.0
# The SDK stage runs on the build machine's own platform and compiles for the target with -a, so a linux/arm64 image
# builds on an amd64 machine without emulating the compiler. The output is framework-dependent IL; the target
# architecture decides the native launcher /app/Server and the runtime target in Server.deps.json. The container
# starts with `dotnet Server.dll`. The final stage's few RUN steps still run in the target's runtime image, so a
# build for the other architecture needs QEMU (Docker Desktop has it; see docs/hosting.md for Docker Engine).
# BUILDPLATFORM and TARGETARCH come from BuildKit. `docker build` uses BuildKit when the buildx plugin is installed
# (Docker Desktop, and Docker Engine 23 and later with docker-buildx); `docker buildx version` shows it. The legacy
# builder stops at this line.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0@sha256:8c6edfb26c85153f236d26efebd9ad349aec403583f343f201ee67838b23658d AS build
# amd64 or arm64, from --platform (the build machine's own platform without it). The SDK reads amd64 as x64. The
# image is tested on these two platforms only.
ARG TARGETARCH
RUN case "$TARGETARCH" in amd64|arm64) ;; \
      *) echo "Unsupported or missing platform architecture '$TARGETARCH'. Build with BuildKit for linux/amd64 or linux/arm64." >&2; exit 1 ;; \
    esac
WORKDIR /src
COPY ["Server/Server.csproj", "Server/"]
RUN dotnet restore "Server/Server.csproj" -a "$TARGETARCH"
COPY . .
WORKDIR "/src/Server"
# The context has no .git; pass the build id with --build-arg MP_GIT_HASH=<build id>. For a release that is the one
# line of deploy/release-build.txt, which matches the build string of the Workshop mod.
ARG MP_GIT_HASH
# Without the hash the server reports a bare version, and every client with sameBuildOnly (the default) is refused.
RUN test -n "$MP_GIT_HASH" || { echo "Pass the commit with --build-arg MP_GIT_HASH=<short sha>." >&2; exit 1; }
# The build id is exactly 7 lowercase hex characters. Any other value would end up in the version string, and no
# client would join that server.
RUN case "$MP_GIT_HASH" in [0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f]) ;; \
      *) echo "MP_GIT_HASH must be exactly 7 lowercase hex characters, such as the line of deploy/release-build.txt." >&2; exit 1 ;; \
    esac
ENV MP_GIT_HASH=$MP_GIT_HASH
RUN dotnet build "Server.csproj" -c Release -o /app/build -a "$TARGETARCH"

FROM build AS publish
# An ARG ends with its stage; this stage declares it again.
ARG TARGETARCH
RUN dotnet publish "Server.csproj" -c Release -o /app/publish -a "$TARGETARCH"

FROM base AS final
WORKDIR /app
# The install directory stays owned by root and read-only for the server's user.
COPY --from=publish /app/publish .
# The server runs as uid 99 and gid 100, nobody and users on Unraid, which own the appdata shares there. In this
# Ubuntu base uid 99 is free and gid 100 is already users. The user owns only /data.
RUN useradd --no-log-init --uid 99 --gid 100 --no-create-home --home-dir /nonexistent --shell /usr/sbin/nologin mpserver \
    && mkdir /data && chown 99:100 /data && chmod 700 /data
# No program in the image keeps a setuid or setgid bit, so nothing in it can raise a user's privileges, also where
# no-new-privileges is not set.
RUN find / -xdev -perm /6000 -type f -exec chmod a-s {} +
# The base image's version label is Ubuntu's; the image tag is this server's version.
LABEL org.opencontainers.image.source="https://github.com/CyberPotato54/Multiplayer" \
      org.opencontainers.image.licenses="MIT" \
      org.opencontainers.image.title="RimWorld Multiplayer dedicated server" \
      org.opencontainers.image.description="The dedicated server of the Multiplayer (LordRevan) fork. The image tag matches the mod's build." \
      org.opencontainers.image.version=""
ENV MP_SERVER_DATA=/data
# The image refuses to start without settings.toml. -e MP_REQUIRE_SETTINGS=0 allows first-time setup from a client
# without one, which leaves the server open to the first connection: use it on a LAN only, never with the port forwarded.
ENV MP_REQUIRE_SETTINGS=1
# Turns off the runtime's debugger, profiler and diagnostics IPC. With them on, the runtime creates two pipes and a
# socket in /tmp at start; with them off it writes nothing outside /data.
ENV DOTNET_EnableDiagnostics=0
# The control socket lives on the /tmp tmpfs, the one writable place outside /data in the read-only container. The
# server creates /tmp/rimworld-mp with mode 700 and the socket with mode 600; docker exec runs as uid 99 and reaches it.
ENV MP_CTL_SOCKET=/tmp/rimworld-mp/ctl.sock
RUN printf '#!/bin/sh\nexec dotnet /app/Server.dll --ctl "$@"\n' > /usr/local/bin/mpctl && chmod 755 /usr/local/bin/mpctl
VOLUME /data
EXPOSE 30502/udp
HEALTHCHECK --interval=60s --timeout=10s --start-period=30s --retries=3 CMD ["dotnet", "Server.dll", "--health"]
USER 99:100
ENTRYPOINT ["dotnet", "Server.dll"]
