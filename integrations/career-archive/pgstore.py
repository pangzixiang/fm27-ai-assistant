"""PostgreSQL connections for the two ingestion jobs. SQLite is only used offline."""

from contextlib import contextmanager

import psycopg


class Row(tuple):
    def __new__(cls, columns, values):
        obj = super().__new__(cls, values)
        obj.columns = columns
        return obj

    def keys(self):
        return self.columns.keys()

    def __getitem__(self, key):
        return super().__getitem__(self.columns[key] if isinstance(key, str) else key)


def row_factory(cursor):
    columns = {c.name: i for i, c in enumerate(cursor.description or ())}
    return lambda values: Row(columns, values)


class IngestConnection:
    """The workers use qmark parameters in fixed SQL shared with the offline tests."""

    def __init__(self, db):
        self.db = db

    def execute(self, sql, params=()):
        return self.db.execute(sql.replace("?", "%s"), params)

    def executemany(self, sql, params):
        with self.db.cursor() as cursor:
            cursor.executemany(sql.replace("?", "%s"), params)


@contextmanager
def writer():
    # Serialize projections, cursor advances and goal edits just like a single
    # SQLite writer. Network polling happens outside this transaction.
    with psycopg.connect(connect_timeout=5, row_factory=row_factory) as db:
        db.execute("SET LOCAL lock_timeout='12s'")
        db.execute("SELECT pg_advisory_xact_lock(272701)")
        yield IngestConnection(db)
