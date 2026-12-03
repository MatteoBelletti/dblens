#!/usr/bin/env python3
"""The case study of docs/case-study.md: what dblens predicts about a migration, and what the migration does.

    scripts/case-study.py <server command> [args...]      e.g.  scripts/case-study.py dblens

Needs dblens_scale (scripts/scale-demo.sh) and psql. For the migration of the EF fixtures (EfOperations.sql) it
  1. asks dblens: compare_ef_model on the scaled database, then check_migration_safety on the script;
  2. copies dblens_scale (CREATE DATABASE ... TEMPLATE) and runs the script's statements one at a time, each on its own,
     while two writers insert into orders and products as fast as they can, and records for each: its duration, whether
     it rewrote a table (relfilenode), the WAL it wrote, and the longest insert that was waiting while it ran;
  3. runs the whole script again on a fresh copy, as EF Core does: one transaction.
It prints a Markdown table. The admin login is the one of the demo's compose file (PGHOST, PGPORT, PGUSER, PGPASSWORD override it).
Standard library only."""
import importlib.util
import json
import os
import subprocess
import sys
import threading
import time

sys.dont_write_bytecode = True

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
FIXTURES = os.path.join(ROOT, "tests", "DbLens.Tests", "Fixtures", "EfSnapshots", "ef10", "PostgreSql")
ENV = {**os.environ, "PGHOST": os.environ.get("PGHOST", "localhost"), "PGPORT": os.environ.get("PGPORT", "5433"),
       "PGUSER": os.environ.get("PGUSER", "postgres"), "PGPASSWORD": os.environ.get("PGPASSWORD", "devpassword")}
READER = "Host={h};Port={p};Database={d};Username=dblens_reader;Password=readerpassword"

spec = importlib.util.spec_from_file_location("smoke_client", os.path.join(ROOT, "scripts", "smoke-client.py"))
smoke = importlib.util.module_from_spec(spec)
spec.loader.exec_module(smoke)


def psql(database, sql, *args):
    result = subprocess.run(["psql", "-qAt", "-v", "ON_ERROR_STOP=1", "-d", database, *args, "-c", sql],
                            env=ENV, capture_output=True, text=True)
    if result.returncode != 0:
        raise SystemExit(f"psql: {result.stderr.strip()}")
    return result.stdout.strip()


def filenodes(database):
    rows = psql(database, "SELECT c.relname || '=' || c.relfilenode FROM pg_class c "
                          "WHERE c.relnamespace = 'shop'::regnamespace AND c.relkind = 'r'")
    return dict(r.split("=") for r in rows.splitlines())


def lsn(database):
    return psql(database, "SELECT pg_current_wal_insert_lsn()")


def wal_bytes(database, start):
    return int(psql(database, f"SELECT pg_wal_lsn_diff(pg_current_wal_insert_lsn(), '{start}')::bigint"))


class Writer(threading.Thread):
    """One session inserting one row at a time, as fast as the server lets it; every insert is timed."""

    def __init__(self, database, name, insert):
        super().__init__(daemon=True)
        self.name = name
        self.insert = insert
        self.operations = []
        self.stop = False
        self.process = subprocess.Popen(["psql", "-qAt", "-d", database], env=ENV, stdin=subprocess.PIPE,
                                        stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True, bufsize=1)

    def run(self):
        n = 0
        while not self.stop:
            n += 1
            started = time.time()
            self.process.stdin.write(f"{self.insert.format(n=n, who=self.name)};\nSELECT 'ok';\n")
            self.process.stdin.flush()
            while self.process.stdout.readline().strip() != "ok":
                pass
            self.operations.append((started, time.time()))

    def finish(self):
        self.stop = True
        self.join(timeout=300)
        self.process.stdin.close()


WRITERS = {
    "orders": "INSERT INTO shop.orders (user_id, total, status, created_at) VALUES (1 + {n} % 1000, 10, 'new', now())",
    "products": "INSERT INTO shop.products (name, sku, price, category_id) VALUES ('w', '{who}' || {n} || random(), 9.5, 1 + {n} % 1000)",
}


def stalls(writers, begin, end):
    """The longest insert that was in flight while the window was open, and how many finished in it."""
    longest, done = 0.0, 0
    for writer in writers:
        for started, finished in list(writer.operations):
            if finished >= begin and started <= end:
                longest = max(longest, finished - max(started, begin) if finished > end else finished - started)
                done += finished <= end
    return longest, done


def copy_of_scale(name):
    psql("postgres", f"DROP DATABASE IF EXISTS {name} WITH (FORCE)")
    psql("postgres", f"CREATE DATABASE {name} TEMPLATE dblens_scale")


def predictions(server, script):
    drift = server.tool("compare_ef_model", {"snapshotPath": FIXTURES, "dialect": "PostgreSql", "schema": "shop",
                                             "connectionString": READER.format(h=ENV["PGHOST"], p=ENV["PGPORT"], d="dblens_scale")})
    result = server.tool("check_migration_safety", {
        "ddl": script, "dialect": "PostgreSql", "defaultSchema": "shop",
        "connectionString": READER.format(h=ENV["PGHOST"], p=ENV["PGPORT"], d="dblens_scale")})
    return drift, result


def main():
    script = open(os.path.join(FIXTURES, "EfOperations.sql"), encoding="utf-8-sig").read()
    server = smoke.Server(sys.argv[1:])
    server.call("initialize", {"protocolVersion": "2024-11-05", "capabilities": {}, "clientInfo": {"name": "case-study", "version": "1"}})
    server.send({"jsonrpc": "2.0", "method": "notifications/initialized"})
    drift, result = predictions(server, script)
    server.process.stdin.close()

    out = {"drift": drift, "check": result}
    statements = [s for s in smoke.get(result, "statements")]
    findings = smoke.get(result, "findings")

    def predicted(statement):
        kind, name = smoke.get(statement, "kind"), smoke.get(statement, "objectName")
        hits = [f for f in findings if smoke.get(f, "ruleId") != "migration-summary"
                and smoke.get(smoke.get(f, "metadata"), "kind") == kind and smoke.get(smoke.get(f, "metadata"), "object") == (name or "")]
        return "; ".join(f"{smoke.get(f, 'ruleId').replace('migration-', '')} {smoke.get(f, 'severity')}" for f in hits) or "-"

    copy_of_scale("dblens_scale_run")
    writers = [Writer("dblens_scale_run", name, sql) for name, sql in WRITERS.items()]
    for w in writers:
        w.start()
    time.sleep(3)

    rows = []
    for statement in statements:
        sql = smoke.get(statement, "rawSql")
        kind = smoke.get(statement, "kind")
        before, mark = filenodes("dblens_scale_run"), lsn("dblens_scale_run")
        begin = time.time()
        psql("dblens_scale_run", sql)
        end = time.time()
        rewritten = [t for t, node in filenodes("dblens_scale_run").items() if before.get(t) not in (None, node)]
        longest, done = stalls(writers, begin, end)
        rows.append({"statement": " ".join(sql.split())[:90], "kind": kind, "predicted": predicted(statement),
                     "seconds": round(end - begin, 2), "rewrote": ",".join(rewritten) or "-",
                     "wal_mb": round(wal_bytes("dblens_scale_run", mark) / 1e6, 1), "longest_insert_s": round(longest, 2),
                     "inserts_done": done})
    for w in writers:
        w.finish()
    out["statements"] = rows

    copy_of_scale("dblens_scale_run")
    writers = [Writer("dblens_scale_run", name, sql) for name, sql in WRITERS.items()]
    for w in writers:
        w.start()
    time.sleep(3)
    begin = time.time()
    # The statements dblens read, in one transaction: the script itself leaves the first UPDATE (a Sql() text) without its semicolon.
    whole = "BEGIN;\n" + "".join(smoke.get(s, "rawSql").strip().rstrip(";") + ";\n" for s in statements) + "COMMIT;\n"
    subprocess.run(["psql", "-q", "-d", "dblens_scale_run", "-v", "ON_ERROR_STOP=1"], input=whole, text=True,
                   env=ENV, check=True, capture_output=True)
    end = time.time()
    longest, done = stalls(writers, begin, end)
    for w in writers:
        w.finish()
    out["one_transaction"] = {"seconds": round(end - begin, 2), "longest_insert_s": round(longest, 2), "inserts_done": done}
    psql("postgres", "DROP DATABASE IF EXISTS dblens_scale_run WITH (FORCE)")

    json.dump(out, open(os.environ.get("CASE_STUDY_JSON", "case-study.json"), "w"), indent=1, default=str)
    print("| # | Statement | dblens predicted | s | rewrote | WAL MB | longest insert s | inserts done |")
    print("|--:|---|---|--:|---|--:|--:|--:|")
    for i, r in enumerate(rows, 1):
        print(f"| {i} | `{r['statement']}` | {r['predicted']} | {r['seconds']} | {r['rewrote']} | {r['wal_mb']} | {r['longest_insert_s']} | {r['inserts_done']} |")
    print()
    print("As EF runs it (one transaction):", out["one_transaction"])


if __name__ == "__main__":
    main()
