#!/usr/bin/env python3
"""Calls a built or installed dblens server over stdio the way an MCP client does, and checks three tools
against the demo databases: ping, get_schema, check_migration_safety, for each dialect.

    smoke-client.py <server command> [args...]

Connection strings come from ConnectionStrings__PostgreSql / ConnectionStrings__SqlServer. Standard library only."""
import json
import os
import subprocess
import sys

TIMEOUT = 120


class Server:
    def __init__(self, command):
        self.process = subprocess.Popen(
            command, stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, bufsize=1)
        self.next_id = 0

    def send(self, message):
        self.process.stdin.write(json.dumps(message) + "\n")
        self.process.stdin.flush()

    def call(self, method, params):
        self.next_id += 1
        request_id = self.next_id
        self.send({"jsonrpc": "2.0", "id": request_id, "method": method, "params": params})
        while True:
            line = self.process.stdout.readline()
            if not line:
                raise SystemExit(f"{method}: the server closed stdout")
            message = json.loads(line)
            if message.get("id") == request_id:
                if "error" in message:
                    raise SystemExit(f"{method}: {message['error']}")
                return message["result"]

    def tool(self, name, arguments):
        result = self.call("tools/call", {"name": name, "arguments": arguments})
        text = "".join(c.get("text", "") for c in result.get("content", []))
        if result.get("isError"):
            raise SystemExit(f"{name} failed: {text}")
        return json.loads(text)


def get(obj, key):
    """Property lookup that ignores the case of the key."""
    for k, v in obj.items():
        if k.lower() == key.lower():
            return v
    raise SystemExit(f"no '{key}' in {sorted(obj)}")


def check(condition, message):
    if not condition:
        raise SystemExit(f"FAILED: {message}")
    print(f"ok: {message}")


def main():
    server = Server(sys.argv[1:])
    server.call("initialize", {
        "protocolVersion": "2024-11-05", "capabilities": {},
        "clientInfo": {"name": "dblens-smoke", "version": "1"}})
    server.send({"jsonrpc": "2.0", "method": "notifications/initialized"})

    names = {t["name"] for t in server.call("tools/list", {})["tools"]}
    for tool in ("ping", "get_schema", "check_migration_safety"):
        check(tool in names, f"{tool} is listed")

    for dialect, table in (("PostgreSql", "orders"), ("SqlServer", "orders")):
        ping = server.tool("ping", {"dialect": dialect})
        check(get(ping, "databaseServerVersion"), f"{dialect}: ping reaches the database")

        schema = server.tool("get_schema", {"dialect": dialect})
        tables = [get(o, "name").lower() for sc in get(schema, "schemas") for o in get(sc, "objects")]
        check(table in tables, f"{dialect}: get_schema lists {table} ({len(tables)} tables)")

        result = server.tool("check_migration_safety", {
            "dialect": dialect, "ddl": "DROP TABLE orders;"})
        rules = [get(f, "ruleId") for f in get(result, "findings")]
        check("migration-destructive" in rules, f"{dialect}: check_migration_safety flags DROP TABLE ({rules})")

    server.process.stdin.close()
    server.process.wait(timeout=TIMEOUT)


if __name__ == "__main__":
    main()
