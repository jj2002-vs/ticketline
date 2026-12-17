# GreenMail: a small SMTP and IMAP server for development and CI only (never production).
# Ticketline sends notification emails to it, and tests read the mailboxes through its REST API.
#
# Built from the official standalone jar on Maven Central rather than the greenmail/standalone image, because
# Docker Hub rate-limits anonymous pulls from shared CI runners; both base images come from AWS's public mirror
# of the Docker official images instead.

FROM public.ecr.aws/docker/library/alpine:3.21 AS download
ARG GREENMAIL_VERSION=2.1.17
# Pinned SHA-256 of greenmail-standalone-2.1.17.jar. Change it together with the version.
ARG GREENMAIL_SHA256=305c86a4c0d116e601a65f4316f38065b398e82b84bca1c67216b012bdc72195
RUN apk add --no-cache curl
WORKDIR /download
# The build fails unless the jar matches the pinned SHA-256 and the SHA-1 Maven Central publishes beside it.
RUN set -eux; \
    base="https://repo1.maven.org/maven2/com/icegreen/greenmail-standalone/${GREENMAIL_VERSION}"; \
    jar="greenmail-standalone-${GREENMAIL_VERSION}.jar"; \
    curl -fsSL --retry 3 -o greenmail.jar "${base}/${jar}"; \
    echo "${GREENMAIL_SHA256}  greenmail.jar" | sha256sum -c -; \
    expected="$(curl -fsSL --retry 3 "${base}/${jar}.sha1" | cut -c1-40)"; \
    echo "${expected}  greenmail.jar" | sha1sum -c -

FROM public.ecr.aws/docker/library/eclipse-temurin:21-jre-alpine
RUN adduser -D -H -u 10001 greenmail
COPY --from=download /download/greenmail.jar /opt/greenmail/greenmail.jar
USER greenmail

# SMTP 3025, IMAP 3143 and the REST API on 8080, listening on every interface inside the container.
# auth.disabled: any password works and mailboxes are created on first delivery, so every demo user gets one.
# The support@ mailbox is created up front: it's the one Ticketline's inbound side will read.
ENV GREENMAIL_OPTS="-Dgreenmail.setup.test.smtp -Dgreenmail.setup.test.imap \
-Dgreenmail.hostname=0.0.0.0 -Dgreenmail.api.hostname=0.0.0.0 -Dgreenmail.api.port=8080 \
-Dgreenmail.auth.disabled -Dgreenmail.users=support:support@ticketline.test"
ENV JAVA_OPTS="-Xmx256m"

EXPOSE 3025 3143 8080
HEALTHCHECK --interval=5s --timeout=3s --retries=20 \
    CMD wget -q -O /dev/null http://127.0.0.1:8080/api/service/readiness || exit 1

ENTRYPOINT ["sh", "-c", "exec java $JAVA_OPTS $GREENMAIL_OPTS -jar /opt/greenmail/greenmail.jar"]
