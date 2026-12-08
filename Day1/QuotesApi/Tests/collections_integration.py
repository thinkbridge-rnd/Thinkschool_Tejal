"""Exercise Collection endpoints and the legacy migration using an isolated SQLite database."""

import concurrent.futures
import contextlib
import json
import os
from pathlib import Path
import socket
import sqlite3
import subprocess
import tempfile
import time
import urllib.error
import urllib.request
import uuid


PROJECT = Path(__file__).resolve().parent.parent
DLL = PROJECT / "bin" / "Debug" / "net11.0" / "QuotesApi.dll"


def request(base, method, path, body=None):
    data = None if body is None else json.dumps(body).encode()
    headers = {} if body is None else {"Content-Type": "application/json"}
    req = urllib.request.Request(base + path, data=data, headers=headers, method=method)
    try:
        with urllib.request.urlopen(req, timeout=15) as response:
            content = response.read()
            return response.status, json.loads(content) if content else None, response.headers
    except urllib.error.HTTPError as error:
        content = error.read()
        return error.code, json.loads(content) if content else None, error.headers


def expect(actual, expected):
    assert actual[0] == expected, f"Expected HTTP {expected}, got {actual[0]}: {actual[1]}"
    return actual[1]


def start_server(database, log):
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        port = sock.getsockname()[1]
    base = f"http://127.0.0.1:{port}"
    env = os.environ.copy()
    env["ConnectionStrings__Quotes"] = f"Data Source={database}"
    env["ASPNETCORE_URLS"] = base
    env["ASPNETCORE_ENVIRONMENT"] = "Development"
    process = subprocess.Popen(
        ["dotnet", str(DLL)], cwd=PROJECT, env=env, stdout=log, stderr=subprocess.STDOUT
    )
    for _ in range(150):
        if process.poll() is not None:
            raise RuntimeError(f"Server exited with code {process.returncode}; see {log.name}")
        try:
            request(base, "GET", "/api/quotes")
            return process, base
        except urllib.error.URLError:
            time.sleep(0.1)
    process.terminate()
    process.wait(timeout=10)
    raise RuntimeError(f"Server did not start; see {log.name}")


def stop_server(process):
    process.terminate()
    process.wait(timeout=10)


def main():
    if not DLL.exists():
        raise RuntimeError("Build the API before running this test.")

    with tempfile.TemporaryDirectory(prefix="quotes-collections-test-") as directory:
        database = Path(directory) / "legacy.db"
        with contextlib.closing(sqlite3.connect(database)) as db:
            db.executescript("""
                CREATE TABLE "__EFMigrationsHistory" (
                    "MigrationId" TEXT NOT NULL PRIMARY KEY,
                    "ProductVersion" TEXT NOT NULL
                );
                INSERT INTO "__EFMigrationsHistory" VALUES
                    ('20261207082653_InitialCreate', '11.0.0');
                CREATE TABLE "Quotes" (
                    "Id" INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
                    "Author" TEXT NOT NULL,
                    "Text" TEXT NOT NULL
                );
                INSERT INTO "Quotes" ("Id", "Author", "Text")
                    VALUES (42, 'Legacy author', 'Legacy text');
                INSERT INTO "Quotes" ("Id", "Author", "Text")
                    VALUES (-1, 'Negative ID', 'Another legacy quote');
            """)

        log_path = Path(directory) / "server.log"
        with open(log_path, "w+", encoding="utf-8") as log:
            process = None
            try:
                process, base = start_server(database, log)
                legacy_id = "00000000-0000-0000-0000-00000000002A"
                legacy = expect(request(base, "GET", f"/api/quotes/{legacy_id}"), 200)
                assert legacy["author"] == "Legacy author" and legacy["text"] == "Legacy text"
                negative = expect(request(
                    base, "GET", "/api/quotes/00000000-0000-0000-0000-0000FFFFFFFF"), 200)
                assert negative["author"] == "Negative ID"

                owner = str(uuid.uuid4())
                for name in ("", "  ", "ab", "x" * 81, None):
                    expect(request(base, "POST", "/api/collections",
                                   {"name": name, "ownerId": owner}), 400)
                created = request(base, "POST", "/api/collections",
                                  {"name": "  Favorites  ", "ownerId": owner})
                collection = expect(created, 201)
                collection_id = collection["id"]
                path = f"/api/collections/{collection_id}"
                assert created[2]["Location"] == path
                assert collection["name"] == "Favorites" and collection["items"] == []

                for name in ("abc", "x" * 80):
                    expect(request(base, "POST", "/api/collections",
                                   {"name": name, "ownerId": owner}), 201)
                missing = str(uuid.uuid4())
                expect(request(base, "POST", f"/api/collections/{missing}/items",
                               {"quoteId": legacy_id}), 404)
                expect(request(base, "POST", path + "/items",
                               {"quoteId": missing}), 404)
                expect(request(base, "POST", path + "/items",
                               {"quoteId": legacy_id}), 204)
                expect(request(base, "POST", path + "/items",
                               {"quoteId": legacy_id}), 409)
                current = expect(request(base, "GET", path), 200)
                assert len(current["items"]) == 1
                assert uuid.UUID(current["items"][0]["quoteId"]) == uuid.UUID(legacy_id)
                assert current["items"][0]["addedAt"].endswith(("+00:00", "Z"))

                stop_server(process)
                process = None
                process, base = start_server(database, log)
                current = expect(request(base, "GET", path), 200)
                assert len(current["items"]) == 1
                assert uuid.UUID(current["items"][0]["quoteId"]) == uuid.UUID(legacy_id)
                expect(request(base, "DELETE", f"{path}/items/{legacy_id}"), 204)
                expect(request(base, "DELETE", f"{path}/items/{legacy_id}"), 404)
                assert expect(request(base, "GET", path), 200)["items"] == []

                quote_ids = []
                for index in range(51):
                    quote = expect(request(base, "POST", "/api/quotes",
                                           {"author": "Test", "text": f"Quote {index}"}), 201)
                    quote_ids.append(quote["id"])
                for quote_id in quote_ids[:49]:
                    expect(request(base, "POST", path + "/items", {"quoteId": quote_id}), 204)

                def add(quote_id):
                    return request(base, "POST", path + "/items", {"quoteId": quote_id})

                with concurrent.futures.ThreadPoolExecutor(max_workers=2) as executor:
                    statuses = sorted(result[0] for result in executor.map(add, quote_ids[49:]))
                assert statuses == [204, 409], f"Unexpected concurrent results: {statuses}"
                items = expect(request(base, "GET", path), 200)["items"]
                assert len(items) == 50
                present_ids = {item["quoteId"].lower() for item in items}
                remaining = next(quote_id for quote_id in quote_ids[49:]
                                 if quote_id.lower() not in present_ids)
                limit = request(base, "POST", path + "/items", {"quoteId": remaining})
                expect(limit, 409)
                assert limit[1]["title"] == "Collection item limit exceeded"
                expect(request(base, "POST", path + "/items", {"quoteId": quote_ids[0]}), 409)

                stop_server(process)
                process = None
                process, base = start_server(database, log)
                assert len(expect(request(base, "GET", path), 200)["items"]) == 50
                print("PASS: legacy migration, creation, name validation, add/remove, "
                      "missing resources, duplicate, 50-item limit, concurrency, restart persistence")
            except Exception:
                log.flush()
                log.seek(0)
                print(log.read())
                raise
            finally:
                if process is not None:
                    stop_server(process)


if __name__ == "__main__":
    main()
