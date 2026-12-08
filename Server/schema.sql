-- Run once in a PostgreSQL database dedicated to Mosy. Back up existing data first.
BEGIN;

CREATE TABLE IF NOT EXISTS mosy_accounts (
	id uuid PRIMARY KEY,
	name text NOT NULL,
	phone text NOT NULL UNIQUE,
	role text NOT NULL CHECK (role IN ('Admin', 'Xodim')),
	password_hash text NOT NULL,
	mfy text NOT NULL DEFAULT '',
	email text NOT NULL DEFAULT '',
	telegram_username text NOT NULL DEFAULT '',
	deleted_at timestamptz
);

CREATE UNIQUE INDEX IF NOT EXISTS mosy_single_admin ON mosy_accounts (role) WHERE role = 'Admin';

CREATE TABLE IF NOT EXISTS mosy_invites (
	code_hash bytea PRIMARY KEY,
	created_by uuid NOT NULL REFERENCES mosy_accounts(id),
	expires_at timestamptz NOT NULL,
	consumed_at timestamptz
);

CREATE TABLE IF NOT EXISTS mosy_sessions (
	token_hash bytea PRIMARY KEY,
	account_id uuid NOT NULL REFERENCES mosy_accounts(id),
	expires_at timestamptz NOT NULL
);
CREATE INDEX IF NOT EXISTS mosy_sessions_account_id ON mosy_sessions (account_id);

CREATE TABLE IF NOT EXISTS mosy_tasks (
	id uuid PRIMARY KEY,
	title text NOT NULL,
	description text NOT NULL,
	due_at timestamptz NOT NULL,
	required_extension text NOT NULL,
	created_by uuid NOT NULL REFERENCES mosy_accounts(id),
	version bigint NOT NULL DEFAULT 1
);

CREATE TABLE IF NOT EXISTS mosy_task_assignments (
	task_id uuid NOT NULL REFERENCES mosy_tasks(id) ON DELETE CASCADE,
	employee_id uuid NOT NULL REFERENCES mosy_accounts(id),
	PRIMARY KEY (task_id, employee_id)
);
CREATE INDEX IF NOT EXISTS mosy_task_assignments_employee ON mosy_task_assignments (employee_id);

ALTER TABLE mosy_accounts ENABLE ROW LEVEL SECURITY;
ALTER TABLE mosy_invites ENABLE ROW LEVEL SECURITY;
ALTER TABLE mosy_sessions ENABLE ROW LEVEL SECURITY;
ALTER TABLE mosy_tasks ENABLE ROW LEVEL SECURITY;
ALTER TABLE mosy_task_assignments ENABLE ROW LEVEL SECURITY;
REVOKE ALL ON mosy_accounts, mosy_invites, mosy_sessions, mosy_tasks, mosy_task_assignments FROM PUBLIC;

COMMIT;
