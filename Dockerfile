FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY . .
RUN dotnet publish src/Partnerly.Web/Partnerly.Web.csproj -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
# Apply the Ubuntu glibc security fix until it is included in the base image.
RUN apt-get update \
    && apt-get install -y --no-install-recommends --only-upgrade libc6 libc-bin \
    && dpkg --compare-versions "$(dpkg-query -W -f='${Version}' libc6)" ge 2.39-0ubuntu8.13 \
    && dpkg --compare-versions "$(dpkg-query -W -f='${Version}' libc-bin)" ge 2.39-0ubuntu8.13 \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out .
RUN mkdir -p /home/app/.aspnet/DataProtection-Keys /home/app/files && chown -R app:app /home/app/.aspnet /home/app/files
# Runs as the image's non-root "app" user.
USER app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DataProtection__KeysPath=/home/app/.aspnet/DataProtection-Keys
EXPOSE 8080
# The runtime image has no curl: the app probes its own /health endpoint.
HEALTHCHECK --interval=30s --timeout=5s --start-period=40s --retries=3 CMD ["dotnet", "Partnerly.Web.dll", "--healthcheck"]
ENTRYPOINT ["dotnet", "Partnerly.Web.dll"]
