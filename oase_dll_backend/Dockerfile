FROM mcr.microsoft.com/dotnet/sdk:8.0-bookworm-slim AS build
WORKDIR /src
COPY Oase.Backend.csproj ./
COPY src/ ./src/
RUN dotnet publish Oase.Backend.csproj -c Release -o /out --no-self-contained /p:UseAppHost=false
FROM mcr.microsoft.com/dotnet/aspnet:8.0-bookworm-slim
WORKDIR /app
COPY --from=build /out/ ./
ENV ASPNETCORE_URLS=http://0.0.0.0:8099 OASE_DLL_DIR=/share/oase-dlls OASE_CERT_DIR=/data/certs
EXPOSE 8099
ENTRYPOINT ["dotnet", "Oase.Backend.dll"]
