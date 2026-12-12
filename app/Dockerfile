FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["shared/PulseCheck.Shared.csproj", "shared/"]
COPY ["api/PulseCheck.Api.csproj", "api/"]
RUN dotnet restore "api/PulseCheck.Api.csproj"

COPY . .
RUN dotnet publish "api/PulseCheck.Api.csproj" -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
EXPOSE 8080

COPY --from=build /app/publish .
USER app
ENTRYPOINT ["dotnet", "PulseCheck.Api.dll"]