# The backend: SudokuLib.Api.Host, plus the multisudoku CLI so that the store can be filled and
# rated from inside the running container.
#
# Built natively on whatever it is going to run on — amd64 on a laptop, arm64 on the Pi 5. That is
# the reason this is an ordinary multi-stage build rather than a cross-publish: the Pi has an NVMe
# disk and 16 GB of memory and builds this in a couple of minutes, which is less trouble than
# emulating aarch64 under qemu on the development machine.

# ---- the two front ends ---------------------------------------------------------------------
# Built into the image and served by the host itself, from the same origin as the API. That is what
# makes the session cookie same-site, CORS irrelevant and the service worker's scope the whole app;
# see FrontEnds.cs for the rest of the reasoning. It costs a node toolchain in the build and nothing
# at all at runtime - what comes out is a few hundred kilobytes of static files.

FROM node:26-alpine AS ui
WORKDIR /ui

# Node no longer ships corepack since version 25.
RUN npm install -g corepack && corepack enable

# The whole workspace at once rather than the usual manifests-first dance. The layer cache buys
# little here: the Pi builds this a handful of times a year, and pnpm install for two small apps is
# a fraction of the dotnet publish that follows it.
COPY ui/ ./

RUN pnpm install --frozen-lockfile && pnpm build


# ---- the backend ------------------------------------------------------------------------------

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY Directory.Build.props ./
COPY src/ src/

# The host and the CLI go to separate directories so that neither can overwrite a file the other
# needs; they share every dependency, so the second publish is nearly free.
#
# -maxcpucount:2 because the Pi is shared. The build is the one part of a deployment that leans on
# the machine, and MSBuild would otherwise put a worker on each of the four cores for a couple of
# minutes while SabaiThai and InfluxDB are still expected to answer. Two is slower and quieter.
RUN dotnet publish src/Api.Host/SudokuLib.Api.Host.csproj -c Release -o /app -maxcpucount:2 \
 && dotnet publish src/Cli/SudokuLib.Cli.csproj -c Release -o /app/cli -maxcpucount:2


FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime

# curl is here for the health check, and is worth the few megabytes for being able to ask a
# container on a headless Pi what it thinks of itself.
RUN apt-get update \
 && apt-get install -y --no-install-recommends curl \
 && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /app ./

# The committed corpora, about half a megabyte. The 670 MB players-forum set is excluded by
# .dockerignore; import it into the volume separately if it is ever wanted.
COPY Resources/ /app/Resources/

# One directory per front end, which is what FrontEnds.cs looks for. Which of the two a request is
# served depends on the hostname it arrived on - Ui:BuilderHost names the builder's - so that one
# Cloudflare Access application can cover the builder and every api call it makes, and neither can
# be reached from the player's hostname at all.
COPY --from=ui /ui/apps/ui-app/dist/ /app/wwwroot/player/
COPY --from=ui /ui/apps/ui-builder/dist/ /app/wwwroot/builder/

# /data is the volume. Creating it in the image with the right owner is what lets a fresh named
# volume come up writable by a non-root process.
RUN mkdir -p /data && chown app:app /data

# Workstation GC, deliberately. Server GC keeps a heap and a collection thread per core, which is
# the right trade on a machine that is only doing this and the wrong one on a Pi shared with
# postgres. It costs rating throughput — measured at about 1.4x — and that work happens on the
# development machine anyway.
# Both stores on the volume, not just the corpus. The compose file says the same thing and used to
# be the only place that did, which left the image's own default at a file beside the assembly —
# inside the container, on a layer, gone with the next deploy. It went unnoticed because it worked:
# the read-only root filesystem is what turned a silent data-loss trap into a refusal to start.
ENV MULTISUDOKU_DB=/data/multisudoku.db \
    MULTISUDOKU_USER_DB=/data/multisudoku.user.db \
    MULTISUDOKU_RESOURCES=/app/Resources \
    ASPNETCORE_URLS=http://+:8080 \
    DOTNET_gcServer=0

VOLUME /data
EXPOSE 8080
USER app

HEALTHCHECK --interval=30s --timeout=5s --start-period=60s --retries=3 \
    CMD curl -fsS http://localhost:8080/api/health || exit 1

ENTRYPOINT ["dotnet", "SudokuLib.Api.Host.dll"]
