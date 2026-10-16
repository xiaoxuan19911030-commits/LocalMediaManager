"""Bounded, destructive TEST FIXTURES ONLY; local Docker or explicit test URL.

Creates no production movie and never mounts a real media library. Keeps the
fixture and evidence; stops only its own container. No volume removal/prune.
"""
import argparse
import concurrent.futures
import json
import pathlib
import secrets
import subprocess
import time
import urllib.request
import uuid


def docker(*args, stdin=None):
    p = subprocess.run(["docker", *args], input=stdin, text=True, encoding="utf-8",
                       stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if p.returncode:
        raise RuntimeError(p.stderr[-2000:])
    return p.stdout.strip()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--image", default="lmm-delete-candidate:local")
    args = parser.parse_args()
    if docker("info", "--format", "{{.Name}}") not in ("docker-desktop", "Docker Desktop"):
        raise RuntimeError("Local test requires Docker Desktop; refusing a remote daemon")
    suffix = uuid.uuid4().hex[:12]
    name = "lmm-test-delete-http-" + suffix
    volume = "lmm-test-delete-data-" + suffix
    media_volume = "lmm-test-delete-media-" + suffix
    fixture = pathlib.Path("tmp", name).resolve()
    fixture.mkdir(parents=True, exist_ok=False)
    media = fixture / "media"
    media.mkdir()
    token = secrets.token_hex(32)
    report = {"fixture": str(fixture), "container": name, "volume": volume, "media_volume": media_volume, "scenarios": []}
    docker("volume", "create", "--label", "com.localmediamanager.test=delete", volume)
    docker("volume", "create", "--label", "com.localmediamanager.test=delete", media_volume)
    docker("run", "-d", "--pull", "never", "--name", name, "--restart", "no",
           "--label", "com.localmediamanager.test=delete",
           "-p", "127.0.0.1::47831",
           "--mount", f"type=volume,source={volume},target=/data",
           "--mount", f"type=volume,source={media_volume},target=/media-roots/0123456789ab",
           "-e", "LMM_DATA_ROOT=/data", "-e", "LMM_MEDIA_AUTHORIZED=1",
           "-e", "LMM_LIBRARY_ROOTS=/media-roots/0123456789ab",
           "-e", "LMM_BRIDGE_TOKEN=" + token, args.image)
    try:
        port = docker("port", name, "47831/tcp").rsplit(":", 1)[1]
        base = "http://127.0.0.1:" + port

        def api(path, data=None, method=None):
            request = urllib.request.Request(base + path,
                data=None if data is None else json.dumps(data).encode(),
                headers={"X-LMM-Session": token, "Content-Type": "application/json"}, method=method)
            with urllib.request.urlopen(request, timeout=15) as response:
                return json.load(response)

        for attempt in range(60):
            try:
                api("/health")
                break
            except Exception:
                if attempt == 59:
                    raise
                time.sleep(1)

        def sql(script):
            # The Python sidecar is a fixture writer, not a product dependency.
            return docker("run", "--rm", "-i", "--pull", "never", "--network", "none",
                          "--mount", f"type=volume,source={volume},target=/data",
                          "--mount", f"type=volume,source={media_volume},target=/media-roots/0123456789ab",
                          "python:3.12-alpine", "python3", "-c", script)

        def seed(start, count):
            sql(f'''import sqlite3,pathlib
db=sqlite3.connect('/data/data/LocalMediaManager.db',timeout=1)
db.execute('PRAGMA foreign_keys=ON')
for i in range({start},{start+count}):
 p=f'/media-roots/0123456789ab/TEST-{{i:03}}'
 for ext in ('.mp4','.jpg','.nfo'): pathlib.Path(p+ext).write_bytes(b'isolated fixture only')
 db.execute("INSERT INTO Movies(Id,Code,Title,NfoPath,CreatedAt,UpdatedAt) VALUES(?,?,?,?,'at','at')",(i,f'TEST-{{i:03}}','Fixture',p+'.nfo'))
 db.execute("INSERT INTO MediaFiles(MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(?,?,?,?,'.mp4',21,'Video','Local',1,'Present','at','at')",(i,p+'.mp4',p+'.mp4',f'TEST-{{i:03}}.mp4'))
 db.execute("INSERT INTO Images(MovieId,ImageType,FilePath,CreatedAt,UpdatedAt) VALUES(?,'Poster',?,'at','at')",(i,p+'.jpg'))
db.commit()
print('seeded')
''')

        # Independent, unselected row for concurrent real HTTP write checks.
        sql("import sqlite3; d=sqlite3.connect('/data/data/LocalMediaManager.db'); d.execute(\"INSERT INTO Movies(Id,Code,Title,CreatedAt,UpdatedAt) VALUES(1000,'KEEP','Unselected fixture','at','at')\"); d.commit()")
        for count, start in ((10, 1), (50, 11)):
            seed(start, count)
            ids = list(range(start, start + count))
            command = {"movieIds": ids, "mode": "permanent", "deleteDatabaseInfo": True}
            begun = time.perf_counter()
            preview = api("/api/delete/preview", command)
            assert len(preview["items"]) == count
            assert all(len(item["files"]) == 3 for item in preview["items"])
            launch = api("/api/delete/execute", {**command, "confirmationToken": preview["confirmationToken"],
                          "confirmOriginalMedia": True, "allowPermanentDelete": True, "confirmCount": count})
            waits = []

            def foreground():
                for i in range(10):
                    at = time.perf_counter()
                    api("/api/videos?limit=10&offset=" + str((i % 2) * 10))
                    api("/api/videos/1000/state", {"favorite": bool(i % 2)}, "PATCH")
                    waits.append(round((time.perf_counter() - at) * 1000, 2))
                    time.sleep(.025)

            with concurrent.futures.ThreadPoolExecutor(max_workers=1) as pool:
                check = pool.submit(foreground)
                for attempt in range(240):
                    page = api("/api/tasks/page?limit=50&offset=0")
                    task = next(t for t in page["items"] if t["id"] == launch["taskId"])
                    if task["status"] not in ("Pending", "Running", "Paused"):
                        break
                    time.sleep(.1)
                check.result()
            assert task["status"] == "Completed", task
            elapsed = round((time.perf_counter() - begun) * 1000, 2)

            evidence = json.loads(sql(f"""import sqlite3,json,pathlib
root=pathlib.Path('/media-roots/0123456789ab')
ids=list(range(1,{start+count}))
assert not list(root.glob('TEST-*.mp4'))
assert all((root/f'TEST-{{i:03}}.jpg').is_file() for i in ids)
assert all((root/f'TEST-{{i:03}}.nfo').is_file() for i in ids)
d=sqlite3.connect('/data/data/LocalMediaManager.db')
print(json.dumps({{'movies':d.execute('SELECT COUNT(*) FROM Movies').fetchone()[0], 'media':d.execute('SELECT COUNT(*) FROM MediaFiles').fetchone()[0], 'images':d.execute('SELECT COUNT(*) FROM Images').fetchone()[0], 'guards':d.execute('SELECT COUNT(*) FROM DeleteProtections').fetchone()[0], 'integrity':d.execute('PRAGMA integrity_check').fetchone()[0], 'fk':list(d.execute('PRAGMA foreign_key_check')), 'wal':d.execute('PRAGMA journal_mode').fetchone()[0]}}))"""))
            assert evidence == {"movies": 1, "media": 0, "images": 0, "guards": 0, "integrity": "ok", "fk": [], "wal": "wal"}, evidence
            report["scenarios"].append({"count": count, "preview_through_completion_ms": elapsed,
                "foreground_page_plus_write_ms": waits, "retained_sidecars": 2 * (start + count - 1),
                "task": task, "database": evidence})
        logs = docker("logs", name)
        (fixture / "server.log").write_text(logs, encoding="utf-8")
        assert not any(word in logs for word in ("SQLite Error 5", "database is locked", "SQLITE_BUSY"))
        report["status"] = "PASS"
    finally:
        (fixture / "report.json").write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
        docker("stop", "--timeout", "30", name)
        # Preserve Linux DB volume and fixture for inspection/recovery.
        print(json.dumps({"report": str(fixture / "report.json"), "status": report.get("status", "FAILED"),
                          "retained_test_volume": volume}, ensure_ascii=False))


if __name__ == "__main__":
    main()
