# VoX triple store: Apache Jena Fuseki on TDB2.
#
# Built from the official Apache distribution rather than a third-party image so that
# the version is exactly what the technical report claims, the archive is checksum
# verified, and no unreviewed third-party code is in the container. The checksum
# below is the SHA-512 Apache publishes next to the archive.
#
# Apache Jena is licensed under the Apache License 2.0 (see THIRD-PARTY-NOTICES.md).

FROM eclipse-temurin:21-jre-noble

ARG JENA_VERSION=6.1.0
ARG FUSEKI_SHA512=75457f45d14397876a41ed51abe7ae5d2f1e708dfe1315765f858158bc5c6813bc036ec1539ddc4dffd26201f5cc31fadec299ca5c3dc2548b723513ed31d326

ENV FUSEKI_HOME=/opt/fuseki \
    FUSEKI_BASE=/fuseki \
    JAVA_OPTIONS="-Xmx1g"

RUN set -eux; \
    apt-get update; \
    apt-get install -y --no-install-recommends curl ca-certificates; \
    rm -rf /var/lib/apt/lists/*; \
    curl -fsSL -o /tmp/fuseki.tar.gz \
      "https://archive.apache.org/dist/jena/binaries/apache-jena-fuseki-${JENA_VERSION}.tar.gz"; \
    echo "${FUSEKI_SHA512}  /tmp/fuseki.tar.gz" | sha512sum -c -; \
    mkdir -p "${FUSEKI_HOME}"; \
    tar -xzf /tmp/fuseki.tar.gz -C "${FUSEKI_HOME}" --strip-components=1; \
    rm /tmp/fuseki.tar.gz; \
    mkdir -p "${FUSEKI_BASE}/configuration" "${FUSEKI_BASE}/databases"

# Dataset assembler: the vox dataset on TDB2.
COPY vox.ttl ${FUSEKI_BASE}/configuration/vox.ttl

# Run as a non-root user; TDB2 needs write access to the database directory only.
RUN set -eux; \
    groupadd -r fuseki && useradd -r -g fuseki fuseki; \
    chown -R fuseki:fuseki "${FUSEKI_BASE}"
USER fuseki

WORKDIR ${FUSEKI_HOME}
EXPOSE 3030

# --localhost is deliberately NOT used: the container must be reachable from the
# other services on the internal Docker network. Exposure to the outside world is
# controlled by the port mapping and the reverse proxy, not by Fuseki itself.
ENTRYPOINT ["java", "-jar", "/opt/fuseki/fuseki-server.jar"]
CMD ["--port=3030"]
