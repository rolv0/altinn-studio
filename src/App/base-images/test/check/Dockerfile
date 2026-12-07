FROM ghcr.io/altinn/altinn-studio/forms-app-dotnet-build:9-11.0 AS build
WORKDIR /check
COPY Check.csproj .
RUN dotnet restore Check.csproj
COPY Program.cs .
RUN dotnet publish Check.csproj --configuration Release --output /check_output

FROM ghcr.io/altinn/altinn-studio/forms-app-dotnet:9-11.0
WORKDIR /check
COPY --from=build /check_output .
ENTRYPOINT ["dotnet", "Check.dll"]
