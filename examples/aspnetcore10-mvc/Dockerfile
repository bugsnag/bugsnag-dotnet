# See https://aka.ms/customizecontainer to learn how to customize your debug container and how Visual Studio uses this Dockerfile to build your images for faster debugging.

# Depending on the operating system of the host machines(s) that will build or run the containers, the image specified in the FROM statement may need to be changed.
# For more information, please see https://aka.ms/containercompat

# This stage is used when running from VS in fast mode (Default for Debug configuration)
FROM mcr.microsoft.com/dotnet/aspnet:10.0-nanoserver-ltsc2022 AS base
WORKDIR /app
EXPOSE 8080
EXPOSE 8081


# This stage is used to build the service project
FROM mcr.microsoft.com/dotnet/sdk:10.0-nanoserver-ltsc2022 AS build
ARG BUILD_CONFIGURATION=Release
# The build context is the repository root (see DockerfileContext in aspnetcore10-mvc.csproj), so that the
# locally packed notifier in build/packages is available. Run `.\build.ps1 --Target Pack` first.
# nuget.config refers to ../../build/packages, so keep the same relative layout under /src.
WORKDIR /src
COPY ["build/packages/", "build/packages/"]
COPY ["examples/aspnetcore10-mvc/nuget.config", "examples/aspnetcore10-mvc/"]
COPY ["examples/aspnetcore10-mvc/aspnetcore10-mvc.csproj", "examples/aspnetcore10-mvc/"]
WORKDIR "/src/examples/aspnetcore10-mvc"
RUN dotnet restore "./aspnetcore10-mvc.csproj"
COPY ["examples/aspnetcore10-mvc/", "."]
RUN dotnet build "./aspnetcore10-mvc.csproj" -c %BUILD_CONFIGURATION% -o /app/build

# This stage is used to publish the service project to be copied to the final stage
FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./aspnetcore10-mvc.csproj" -c %BUILD_CONFIGURATION% -o /app/publish /p:UseAppHost=false

# This stage is used in production or when running from VS in regular mode (Default when not using the Debug configuration)
FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "aspnetcore10-mvc.dll"]