-- Run once per schema. Applying the schema never starts a career.
CREATE TABLE IF NOT EXISTS dispatch_control (
    singleton boolean PRIMARY KEY DEFAULT true CHECK (singleton),
    enabled boolean NOT NULL DEFAULT false,
    revision bigint NOT NULL DEFAULT 0,
    heartbeat timestamptz
);
INSERT INTO dispatch_control(singleton) VALUES (true) ON CONFLICT DO NOTHING;

CREATE TABLE IF NOT EXISTS dispatch_jobs (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    request_id text NOT NULL UNIQUE,
    source_seq bigint NOT NULL UNIQUE,
    branch text NOT NULL, day date NOT NULL, club text NOT NULL,
    save_stamp text NOT NULL, last_match text NOT NULL,
    phase text NOT NULL CHECK (phase IN ('queued','waiting','sending','running','blocked','finished','done')),
    reason text NOT NULL,
    admission_id text UNIQUE, generation bigint,
    updated_at timestamptz NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX IF NOT EXISTS dispatch_one_open ON dispatch_jobs ((true))
  WHERE phase IN ('queued','waiting','sending','running','blocked');
CREATE TABLE IF NOT EXISTS dispatch_events (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    job bigint REFERENCES dispatch_jobs,
    at timestamptz NOT NULL DEFAULT now(),
    kind text NOT NULL, reason text NOT NULL
);
