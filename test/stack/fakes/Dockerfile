# Fake indexer (Newznab + Torznab), read-only NNTP server, HTTP torrent tracker and the release
# generator for the throwaway test stack. Everything here serves locally generated test files only.
FROM python:3.13-alpine
RUN apk add --no-cache 7zip par2cmdline ffmpeg font-dejavu fontconfig
WORKDIR /app
COPY jdpfakes /app/jdpfakes
ENV PYTHONUNBUFFERED=1 PYTHONPATH=/app
CMD ["python", "-s", "-m", "jdpfakes.server"]
