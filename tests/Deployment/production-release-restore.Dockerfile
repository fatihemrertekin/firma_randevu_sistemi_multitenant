FROM postgres:18.6-trixie
RUN apt-get update && apt-get install -y --no-install-recommends python3 && rm -rf /var/lib/apt/lists/*
COPY deploy/production_release.py deploy/release_restore.py deploy/release_capacity.py /release/
