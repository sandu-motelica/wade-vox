# Recommendation API container.
#
# An independently deployable service: its own image, its own process, its own port,
# its own configuration. It shares exactly two things with the Core API -- the SPARQL
# query files and the token signing key -- and neither of them is code.
#
# What it is NOT given is the point. There is no update endpoint and no graph-store
# endpoint in its environment, so "the Core API is the only writer to the triple
# store" holds because this container has nowhere to write to, not because its code
# chooses not to.
#
# The build context is the REPOSITORY ROOT, because semantic/ lives at the root and a
# Dockerfile cannot read above its context:
#   docker build -f services/recommendation-api/Dockerfile .

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY services/recommendation-api/src/Vox.RecommendationApi/Vox.RecommendationApi.csproj \
     services/recommendation-api/src/Vox.RecommendationApi/
RUN dotnet restore services/recommendation-api/src/Vox.RecommendationApi/Vox.RecommendationApi.csproj

COPY services/recommendation-api/src/ services/recommendation-api/src/
RUN dotnet publish services/recommendation-api/src/Vox.RecommendationApi/Vox.RecommendationApi.csproj \
    -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends wget \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish .

# Only the queries. The ontology and the shapes are for the writer: this service
# validates nothing because it writes nothing.
COPY --chown=app:app semantic/queries/ /app/semantic/queries/
ENV Recommendation__QueriesPath=/app/semantic/queries

USER app

EXPOSE 8080
ENTRYPOINT ["dotnet", "Vox.RecommendationApi.dll"]
