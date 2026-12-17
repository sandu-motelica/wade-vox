# Core API container.
#
# Multi-stage: the SDK image builds, the runtime image ships. The semantic assets
# (ontology, shapes, SPARQL queries) are copied in, because the API loads them at
# startup and the technical report cites the same files.
#
# The build context is the REPOSITORY ROOT, not services/core-api, because semantic/
# lives at the root and a Dockerfile cannot read above its context. docker-compose.yml
# sets the context accordingly; building this file by hand needs:
#   docker build -f services/core-api/Dockerfile .

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY services/core-api/src/Vox.CoreApi/Vox.CoreApi.csproj services/core-api/src/Vox.CoreApi/
RUN dotnet restore services/core-api/src/Vox.CoreApi/Vox.CoreApi.csproj

COPY services/core-api/src/ services/core-api/src/
RUN dotnet publish services/core-api/src/Vox.CoreApi/Vox.CoreApi.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends wget \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish .

# Semantic assets, mounted at a fixed path the API is configured to read.
COPY --chown=app:app semantic/ /app/semantic/
ENV Vox__SemanticPath=/app/semantic

# Run as the non-root user the base image provides.
USER app

EXPOSE 8080
ENTRYPOINT ["dotnet", "Vox.CoreApi.dll"]
