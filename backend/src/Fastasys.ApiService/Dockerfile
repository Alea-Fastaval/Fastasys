FROM mcr.microsoft.com/dotnet/sdk:10.0 AS restore
WORKDIR /src

COPY nuget.config ./
COPY Fastasys.slnx Directory.Build.props .editorconfig ./
COPY .config/dotnet-tools.json .config/dotnet-tools.json
COPY backend/src/Fastasys.ApiService/Fastasys.ApiService.csproj backend/src/Fastasys.ApiService/
COPY backend/src/Fastasys.Modules.AnnualCalendar/Fastasys.Modules.AnnualCalendar.csproj backend/src/Fastasys.Modules.AnnualCalendar/
COPY backend/src/Fastasys.Persistence/Fastasys.Persistence.csproj backend/src/Fastasys.Persistence/
COPY backend/src/Fastasys.Modules.Boardgames/Fastasys.Modules.Boardgames.csproj backend/src/Fastasys.Modules.Boardgames/
COPY backend/src/Fastasys.Modules.Communications/Fastasys.Modules.Communications.csproj backend/src/Fastasys.Modules.Communications/
COPY backend/src/Fastasys.Modules.Outlets/Fastasys.Modules.Outlets.csproj backend/src/Fastasys.Modules.Outlets/
COPY backend/src/Fastasys.Modules.Voting/Fastasys.Modules.Voting.csproj backend/src/Fastasys.Modules.Voting/
COPY backend/src/Fastasys.Modules.OrganizerAreas/Fastasys.Modules.OrganizerAreas.csproj backend/src/Fastasys.Modules.OrganizerAreas/
COPY backend/src/Fastasys.Modules.Finance/Fastasys.Modules.Finance.csproj backend/src/Fastasys.Modules.Finance/
COPY backend/src/Fastasys.Modules.Tickets/Fastasys.Modules.Tickets.csproj backend/src/Fastasys.Modules.Tickets/
COPY backend/src/Fastasys.Modules.Food/Fastasys.Modules.Food.csproj backend/src/Fastasys.Modules.Food/
COPY backend/src/Fastasys.Modules.Wear/Fastasys.Modules.Wear.csproj backend/src/Fastasys.Modules.Wear/
COPY backend/src/Fastasys.Modules.Rooms/Fastasys.Modules.Rooms.csproj backend/src/Fastasys.Modules.Rooms/
COPY backend/src/Fastasys.Modules.Lodging/Fastasys.Modules.Lodging.csproj backend/src/Fastasys.Modules.Lodging/
COPY backend/src/Fastasys.Modules.HeroForce/Fastasys.Modules.HeroForce.csproj backend/src/Fastasys.Modules.HeroForce/
COPY backend/src/Fastasys.Modules.Activities/Fastasys.Modules.Activities.csproj backend/src/Fastasys.Modules.Activities/
COPY backend/src/Fastasys.Modules.Payments/Fastasys.Modules.Payments.csproj backend/src/Fastasys.Modules.Payments/
COPY backend/src/Fastasys.Modules.Participants/Fastasys.Modules.Participants.csproj backend/src/Fastasys.Modules.Participants/
COPY backend/src/Fastasys.Modules.Signup/Fastasys.Modules.Signup.csproj backend/src/Fastasys.Modules.Signup/
COPY backend/tests/Fastasys.Tests/Fastasys.Tests.csproj backend/tests/Fastasys.Tests/
RUN dotnet restore backend/tests/Fastasys.Tests/Fastasys.Tests.csproj && dotnet tool restore

FROM restore AS build
COPY backend/src/Fastasys.ApiService/ backend/src/Fastasys.ApiService/
COPY backend/src/Fastasys.Modules.AnnualCalendar/ backend/src/Fastasys.Modules.AnnualCalendar/
COPY backend/src/Fastasys.Persistence/ backend/src/Fastasys.Persistence/
COPY backend/src/Fastasys.Modules.Boardgames/ backend/src/Fastasys.Modules.Boardgames/
COPY backend/src/Fastasys.Modules.Communications/ backend/src/Fastasys.Modules.Communications/
COPY backend/src/Fastasys.Modules.Outlets/ backend/src/Fastasys.Modules.Outlets/
COPY backend/src/Fastasys.Modules.Voting/ backend/src/Fastasys.Modules.Voting/
COPY backend/src/Fastasys.Modules.OrganizerAreas/ backend/src/Fastasys.Modules.OrganizerAreas/
COPY backend/src/Fastasys.Modules.Finance/ backend/src/Fastasys.Modules.Finance/
COPY backend/src/Fastasys.Modules.Tickets/ backend/src/Fastasys.Modules.Tickets/
COPY backend/src/Fastasys.Modules.Food/ backend/src/Fastasys.Modules.Food/
COPY backend/src/Fastasys.Modules.Wear/ backend/src/Fastasys.Modules.Wear/
COPY backend/src/Fastasys.Modules.Rooms/ backend/src/Fastasys.Modules.Rooms/
COPY backend/src/Fastasys.Modules.Lodging/ backend/src/Fastasys.Modules.Lodging/
COPY backend/src/Fastasys.Modules.HeroForce/ backend/src/Fastasys.Modules.HeroForce/
COPY backend/src/Fastasys.Modules.Activities/ backend/src/Fastasys.Modules.Activities/
COPY backend/src/Fastasys.Modules.Payments/ backend/src/Fastasys.Modules.Payments/
COPY backend/src/Fastasys.Modules.Participants/ backend/src/Fastasys.Modules.Participants/
COPY backend/src/Fastasys.Modules.Signup/ backend/src/Fastasys.Modules.Signup/
COPY backend/tests/Fastasys.Tests/ backend/tests/Fastasys.Tests/
RUN dotnet build backend/tests/Fastasys.Tests/Fastasys.Tests.csproj --no-restore -c Release

FROM build AS publish
RUN dotnet publish backend/src/Fastasys.ApiService/Fastasys.ApiService.csproj --no-build --no-restore -c Release -o /app/publish

FROM publish AS migrations
WORKDIR /app/publish
ENTRYPOINT ["dotnet", "Fastasys.ApiService.dll", "--migrate-database"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Fastasys.ApiService.dll"]
