#!/bin/sh
set -eu
# Only this root-owned script uses Docker. The site and worker never see docker.sock.
exec /usr/bin/docker exec -i -u hermes -e HERMES_HOME=/opt/data/profiles/fm27 \
  -e FM27_CHAT -e FM27_BRANCH_PREFIX -w /opt/hermes server-hermes \
  python -c "$(cat /opt/fm27-career-archive/relay.py)"
