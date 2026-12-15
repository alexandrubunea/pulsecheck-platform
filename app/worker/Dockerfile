FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["shared/PulseCheck.Shared.csproj", "shared/"]
COPY ["worker/PulseCheck.Worker.csproj", "worker/"]
RUN dotnet restore "worker/PulseCheck.Worker.csproj"

COPY . .
RUN dotnet publish "worker/PulseCheck.Worker.csproj" -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
EXPOSE 8080

USER app
COPY --from=build --chown=app:app /app/publish .
ENTRYPOINT ["dotnet", "PulseCheck.Worker.dll"]