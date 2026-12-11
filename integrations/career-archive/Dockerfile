FROM python:3.12-slim-bookworm
ENV PYTHONDONTWRITEBYTECODE=1 PYTHONUNBUFFERED=1
# SQLite spills large sorts to disk. Only the private data mount is writable.
ENV SQLITE_TMPDIR=/data
WORKDIR /app
COPY goals.py collector.py archive.py views.py recruitment.py tactics_board.py server.py archive.css archive.js ./
USER 10000:10000
CMD ["python","server.py"]
