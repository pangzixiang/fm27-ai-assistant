"""Copy one consistent SQLite snapshot into a NEW schema. Never overwrite a live table."""

import argparse
import json
import os
import sqlite3
import tempfile
from contextlib import closing
from pathlib import Path

import psycopg
from psycopg import sql

from archive import project
from pgstore import IngestConnection, row_factory

TABLES = ("branches", "packets", "matches", "history", "meta", "goal_edits")


def copy(source, target):
    target.execute(Path(__file__).with_name("schema.sql").read_text())
    for table in TABLES:
        with target.cursor() as cur, cur.copy(f"COPY {table} FROM STDIN") as stream:
            for row in source.execute(f"SELECT * FROM {table}"):
                stream.write_row(row)
    target.execute("""SELECT setval(pg_get_serial_sequence('goal_edits','id'),
                       coalesce(max(id),0)+1,false) FROM goal_edits""")
    # A full replay must independently reproduce every match and official flag.
    project(IngestConnection(target), {"kind": "checkpoint"}, "")
    counts = {}
    for table in TABLES:
        before = sorted(source.execute(f"SELECT * FROM {table}"))
        after = sorted(target.execute(f"SELECT * FROM {table}"))
        if before != after:
            raise ValueError(f"{table} differs after import")
        counts[table] = len(before)
    print(json.dumps(counts), "verified, including replay", flush=True)


def migrate(path, preview):
    os.umask(0o077)
    with (
        closing(
            sqlite3.connect(f"{path.resolve().as_uri()}?mode=ro", uri=True)
        ) as live,
        tempfile.NamedTemporaryFile(
            prefix="before-pg-", suffix=".sqlite", dir=path.parent, delete=preview
        ) as tmp,
        closing(sqlite3.connect(tmp.name)) as snap,
    ):
        live.backup(snap)
        if not preview:
            print("Retained backup", tmp.name, flush=True)
        if snap.execute("PRAGMA integrity_check").fetchall() != [("ok",)]:
            raise ValueError("SQLite integrity check failed")
        with psycopg.connect(row_factory=row_factory, connect_timeout=5) as db:
            if db.info.dbname != "fm27_career" or db.info.user != "fm27_career":
                raise ValueError("Unexpected migration target")
            if preview:
                db.execute("CREATE SCHEMA rehearsal")
            schema = "rehearsal" if preview else "public"
            db.execute(
                sql.SQL("SET LOCAL search_path TO {}").format(sql.Identifier(schema))
            )
            copy(snap, db)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("path", type=Path)
    parser.add_argument("--preview", action="store_true")
    args = parser.parse_args()
    migrate(args.path, args.preview)
