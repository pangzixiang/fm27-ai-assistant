"""Render private MediaMTX configuration. Read the publish key on stdin."""
import ipaddress
import re
import sys


def render(address, publisher, key):
    for value in (address, publisher):
        ip = ipaddress.IPv4Address(value)
        if not ip.is_private or ip.is_loopback or ip.is_link_local or ip.is_unspecified:
            raise ValueError("expected a private LAN address")
    if address == publisher or not re.fullmatch("[0-9a-f]{40}", key):
        raise ValueError("invalid live configuration")
    return f"""logLevel: warn
rtsp: false
rtmp: false
moq: false
webrtcAddress: :8889
webrtcLocalUDPAddress: :18189
webrtcIPsFromInterfaces: false
webrtcAdditionalHosts: [{address}]
hlsAddress: :8888
hlsVariant: fmp4
hlsSegmentCount: 5
hlsSegmentDuration: 650ms
hlsPartDuration: 200ms
hlsMuxerCloseAfter: 14s
hlsSegmentMaxSize: 5M
srtAddress: :18890
srtMinLatency: 40ms
authInternalUsers:
  - user: any
    ips: [{publisher}]
    permissions:
      - action: publish
        path: "~^fm_[0-9a-f]{{32}}$"
  - user: any
    permissions:
      - action: read
        path: "~^fm_[0-9a-f]{{32}}$"
paths:
  "~^fm_[0-9a-f]{{32}}$":
    overridePublisher: false
    srtPublishPassphrase: "{key}"
    maxReaders: 3
    record: false
"""


if __name__ == "__main__":
    sys.stdout.write(render(sys.argv[1], sys.argv[2], sys.stdin.read().strip()))
