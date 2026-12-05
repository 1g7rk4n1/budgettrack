# Build stage
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/BudgetTrack/BudgetTrack.csproj src/BudgetTrack/
RUN dotnet restore src/BudgetTrack/BudgetTrack.csproj
COPY src/BudgetTrack/ src/BudgetTrack/
RUN dotnet publish src/BudgetTrack/BudgetTrack.csproj -c Release -o /app/publish --no-restore

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
EXPOSE 10000
ENV ASPNETCORE_URLS=http://+:10000
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "BudgetTrack.dll"]
