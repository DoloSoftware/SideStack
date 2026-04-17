FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY SideStack.sln ./
COPY src/SideStack/SideStack.csproj src/SideStack/
RUN dotnet restore src/SideStack/SideStack.csproj

COPY . .
RUN dotnet publish src/SideStack/SideStack.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=build /app/publish ./

ENTRYPOINT ["dotnet", "SideStack.dll"]
