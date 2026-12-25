"""Lifetime of a single socket-activated media session. Never accept commands."""
import socket


def watch(connection, timeout=20):
    connection.settimeout(timeout)
    try:
        connection.sendall(b"1")
        while connection.recv(1) == b"+":
            pass
    except (TimeoutError, ConnectionError):
        pass


if __name__ == "__main__":
    with socket.socket(fileno=0) as stream:
        watch(stream)
