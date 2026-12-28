FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY ["Larrat.slnx", "./"]
COPY ["src/Larrat.Core/Larrat.Core.csproj", "src/Larrat.Core/"]
COPY ["src/Larrat.Web/Larrat.Web.csproj", "src/Larrat.Web/"]
RUN dotnet restore "src/Larrat.Web/Larrat.Web.csproj"

COPY src/ src/
RUN dotnet publish "src/Larrat.Web/Larrat.Web.csproj" -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app

# Tuning de GC para containers/hardware com pouca RAM (limite heap 256 MB)
ENV DOTNET_gcServer=0 \
    DOTNET_GCConserveMemory=9 \
    DOTNET_GCHeapHardLimit=0x10000000 \
    ASPNETCORE_URLS=http://+:8080

COPY --from=build /app/publish .
RUN mkdir -p /app/uploads

EXPOSE 8080
ENTRYPOINT ["dotnet", "Larrat.Web.dll"]
