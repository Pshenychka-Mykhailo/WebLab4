FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS base
WORKDIR /app
EXPOSE 5000

FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY ["WebLab3.csproj", "./"]
RUN dotnet restore "WebLab3.csproj"
COPY . .
RUN dotnet build "WebLab3.csproj" -c Release -o /app/build

FROM build AS publish
RUN dotnet publish "WebLab3.csproj" -c Release -o /app/publish

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "WebLab3.dll"]
