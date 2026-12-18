"""Exercise Collection endpoints and the legacy migration using an isolated SQLite database."""

import base64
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
DLL = PROJECT / "bin" / "Debug" / "net11.0" / "Piece6.dll"


def request(base, method, path, body=None, token=None):
    data = None if body is None else json.dumps(body).encode()
    headers = {} if body is None else {"Content-Type": "application/json"}
    if token is not None:
        headers["Authorization"] = f"Bearer {token}"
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

    # Set once for this process so every server restart uses the same signing key.
    if not os.environ.get("Jwt__SecretKey"):
        os.environ["Jwt__SecretKey"] = base64.b64encode(os.urandom(32)).decode()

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

                valid_quote = {"author": "Valid author", "text": "Valid text"}
                expect(request(base, "POST", "/api/quotes", valid_quote), 401)
                expect(request(base, "DELETE", f"/api/quotes/{legacy_id}"), 401)
                expect(request(base, "POST", "/api/quotes", valid_quote, "not-a-jwt"), 401)
                expect(request(base, "DELETE", f"/api/quotes/{legacy_id}", token="not-a-jwt"), 401)

                credentials = {"email": "test@example.com", "password": "Test@12345"}
                expect(request(base, "POST", "/api/auth/login",
                               {**credentials, "password": "wrong-password"}), 401)
                token = expect(request(
                    base, "POST", "/api/auth/login", credentials), 200)["access_token"]

                invalid_quote_requests = [
                    ({"author": "  ", "text": "Valid text"}, "Author"),
                    ({"author": "a" * 201, "text": "Valid text"}, "Author"),
                    ({"author": "Valid author", "text": "\t "}, "Text"),
                    ({"author": "Valid author", "text": "t" * 1001}, "Text"),
                ]
                for body, field in invalid_quote_requests:
                    errors = expect(
                        request(base, "POST", "/api/quotes", body, token), 400)
                    assert field in errors["errors"]

                created_quote = expect(request(
                    base, "POST", "/api/quotes",
                    {
                        "author": f" {'A' * 200} ",
                        "text": f"\n{'T' * 1000}\t",
                    }, token), 201)
                quote_id = created_quote["id"]
                assert created_quote["author"] == "A" * 200
                assert created_quote["text"] == "T" * 1000
                expect(request(base, "GET", f"/api/quotes/{quote_id}"), 200)
                expect(request(base, "DELETE", f"/api/quotes/{quote_id}", token=token), 204)
                expect(request(base, "GET", f"/api/quotes/{quote_id}"), 404)
                quote_page = expect(
                    request(base, "GET", "/api/quotes/?page=1&size=100"), 200)
                assert all(quote["id"] != quote_id for quote in quote_page["items"])
                assert quote_page["totalCount"] == 2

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
                expect(request(base, "GET", f"/api/quotes/{quote_id}"), 404)
                quote_page = expect(
                    request(base, "GET", "/api/quotes/?page=1&size=100"), 200)
                assert quote_page["totalCount"] == 2
                assert all(quote["id"] != quote_id for quote in quote_page["items"])
                expect(request(base, "DELETE", f"{path}/items/{legacy_id}"), 204)
                expect(request(base, "DELETE", f"{path}/items/{legacy_id}"), 404)
                assert expect(request(base, "GET", path), 200)["items"] == []

                quote_ids = []
                for index in range(51):
                    quote = expect(request(base, "POST", "/api/quotes",
                                           {"author": "Test", "text": f"Quote {index}"}, token), 201)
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
                print("PASS: authentication, quote validation and soft deletion, collection creation, "
                      "name validation, add/remove, duplicate, 50-item limit, concurrency, "
                      "legacy migration, restart persistence")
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
