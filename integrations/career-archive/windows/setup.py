"""Generate private Windows-MCP configuration once, inside the player's ACL-protected directory."""

import argparse
import ipaddress
import os
import secrets
import socket
from datetime import UTC, datetime, timedelta
from pathlib import Path

from cryptography import x509
from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import ec
from windows_mcp.infrastructure.config import WindowsMCPConfig, write_config


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("controllers", nargs="+", type=ipaddress.IPv4Address)
    args = parser.parse_args()
    folder = Path(__file__).resolve().parent
    os.chdir(folder)
    host = socket.gethostname().split(".")[0].lower()
    if any(
        Path(f).exists() for f in ("server.toml", "server.key", "server.pem", "token")
    ):
        raise SystemExit("Already configured. Rotate credentials explicitly.")
    key = ec.generate_private_key(ec.SECP256R1())
    name = x509.Name([x509.NameAttribute(x509.NameOID.COMMON_NAME, host)])
    now = datetime.now(UTC)
    cert = (
        x509.CertificateBuilder()
        .subject_name(name)
        .issuer_name(name)
        .public_key(key.public_key())
        .serial_number(x509.random_serial_number())
        .not_valid_before(now - timedelta(minutes=10))
        .not_valid_after(now + timedelta(days=730))
        .add_extension(x509.BasicConstraints(ca=False, path_length=None), critical=True)
        .add_extension(
            x509.SubjectAlternativeName(
                [x509.DNSName(host), x509.DNSName(host + ".local")]
            ),
            critical=False,
        )
        .add_extension(
            x509.ExtendedKeyUsage([x509.ExtendedKeyUsageOID.SERVER_AUTH]),
            critical=False,
        )
        .add_extension(
            x509.SubjectKeyIdentifier.from_public_key(key.public_key()), critical=False
        )
        .add_extension(
            x509.AuthorityKeyIdentifier.from_issuer_public_key(key.public_key()),
            critical=False,
        )
        .sign(key, hashes.SHA256())
    )
    pem = serialization.Encoding.PEM
    Path("server.key").write_bytes(
        key.private_bytes(
            pem, serialization.PrivateFormat.PKCS8, serialization.NoEncryption()
        )
    )
    Path("server.pem").write_bytes(cert.public_bytes(pem))
    cfg = WindowsMCPConfig()
    cfg.server.transport = "streamable-http"
    cfg.server.stateless_http = True
    cfg.server.host = "0.0.0.0"
    cfg.server.port = 5729
    cfg.server.auth_key = secrets.token_hex(32)
    cfg.server.ssl_certfile = str(folder / "server.pem")
    cfg.server.ssl_keyfile = str(folder / "server.key")
    cfg.security.ip_allowlist = [str(ip) for ip in args.controllers]
    Path("token").write_text(cfg.server.auth_key, encoding="ascii")
    write_config(cfg, Path("server.toml"))
    print(
        host,
        cert.not_valid_after_utc.isoformat(),
        cert.fingerprint(hashes.SHA256()).hex(),
    )


if __name__ == "__main__":
    main()
