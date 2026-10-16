"""Runs ONLY in the generated isolated Compose project, never a production DB."""
import concurrent.futures
import hashlib
import fcntl
import json
import os
from pathlib import Path
import sqlite3
import time
import urllib.request

DB = Path('/fixture-data/data/LocalMediaManager.db')
MEDIA = Path('/media-roots/0123456789ab')
IMAGES = Path('/fixture-data/MediaStorage')
BASE = os.environ['LMM_TEST_URL']
TOKEN = os.environ['LMM_TEST_TOKEN']
REPORT = {'status': 'STARTED', 'scenarios': [], 'scope': 'isolated generated fixtures only'}


def connection():
    db = sqlite3.connect(DB, timeout=1, isolation_level=None)
    db.execute('PRAGMA foreign_keys=ON')
    return db


def api(path, data=None, method=None):
    req = urllib.request.Request(BASE + path, method=method,
        data=None if data is None else json.dumps(data).encode(),
        headers={'X-LMM-Session': TOKEN, 'Content-Type': 'application/json'})
    with urllib.request.urlopen(req, timeout=15) as response:
        return json.load(response)


def seed(ids):
    with connection() as db:
        db.execute('BEGIN IMMEDIATE')
        try:
            for movie in ids:
                video = MEDIA / f'TEST-{movie:04}.mp4'
                nfo = MEDIA / f'TEST-{movie:04}.nfo'
                poster = IMAGES / f'TEST-{movie:04}.jpg'
                for p in (video, nfo, poster):
                    p.write_bytes(b'isolated deletion fixture')
                db.execute("INSERT INTO Movies(Id,Code,Title,NfoPath,CreatedAt,UpdatedAt) VALUES(?,?,?,?,'at','at')",
                    (movie, f'TEST-{movie:04}', 'Disposable fixture', str(nfo)))
                # Server sees image storage at /data, helper at /fixture-data.
                db.execute("INSERT INTO Images(MovieId,ImageType,FilePath,CreatedAt,UpdatedAt) VALUES(?,'Poster',?,'at','at')",
                    (movie, str(poster).replace('/fixture-data/', '/data/')))
                db.execute("INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(?,1,?,?,?,'.mp4',25,'Video','Local',1,'Present','at','at')",
                    (movie, str(video), str(video), video.name))
                if movie % 10 == 1:
                    part = MEDIA / f'TEST-{movie:04}-part2.mp4'
                    part.write_bytes(b'isolated part two')
                    db.execute("INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(?,1,?,?,?,'.mp4',17,'Video','Local',0,'Present','at','at')",
                        (movie, str(part), str(part), part.name))
            db.commit()
        except BaseException:
            db.rollback()
            raise


def launch(ids, before_execute=None):
    cmd = {'movieIds': ids, 'mode': 'permanent', 'deleteDatabaseInfo': True}
    preview = api('/api/delete/preview', cmd)
    assert len(preview['items']) == len(ids)
    if before_execute:
        before_execute(preview)
    result = api('/api/delete/execute', {**cmd, 'confirmationToken': preview['confirmationToken'],
        'confirmOriginalMedia': True, 'confirmCount': len(ids), 'allowPermanentDelete': True})
    return result['taskId'], preview


def wait(task_id, poll=.1, attempts=300):
    for _ in range(attempts):
        tasks = api('/api/tasks/page?limit=50&offset=0')['items']
        task = next(t for t in tasks if t['id'] == task_id)
        if task['status'] in ('Completed', 'CompletedWithErrors', 'Failed', 'Cancelled', 'Blocked', 'NoResult'):
            return task
        time.sleep(poll)
    raise TimeoutError('Bounded fixture task did not finish')


def verify_db(expected_movies):
    with connection() as db:
        result = {'movies': db.execute('SELECT COUNT(*) FROM Movies').fetchone()[0],
                  'integrity': db.execute('PRAGMA integrity_check').fetchone()[0],
                  'foreign_keys': list(db.execute('PRAGMA foreign_key_check')),
                  'guards': db.execute('SELECT COUNT(*) FROM DeleteProtections').fetchone()[0],
                  'wal': db.execute('PRAGMA journal_mode').fetchone()[0]}
    assert result == {'movies': expected_movies, 'integrity': 'ok', 'foreign_keys': [], 'guards': 0, 'wal': 'wal'}, result
    return result


def main():
    assert os.environ.get('LMM_DISPOSABLE_FIXTURE') == 'delete-isolated-20261016'
    assert BASE == 'http://server:47831', 'Only the isolated Compose service is permitted'
    assert DB.is_file() and MEDIA.is_dir() and IMAGES.is_dir()
    with connection() as db:
        assert db.execute('SELECT COUNT(*) FROM Movies').fetchone()[0] == 0, 'Refusing nonempty/production database'
        assert db.execute('SELECT COUNT(*) FROM Tasks').fetchone()[0] == 0, 'Refusing a reused business database'
        assert not list(MEDIA.iterdir()), 'Refusing an existing media directory'
        db.execute("INSERT INTO Libraries(Id,Name,IsEnabled,CreatedAt,UpdatedAt,LibraryType) VALUES(1,'Disposable deletion fixtures',1,'at','at','Local')")
        db.execute("INSERT INTO LibraryFolders(LibraryId,FolderPath,NormalizedPath,CreatedAt,UpdatedAt) VALUES(1,?,?,'at','at')", (str(MEDIA), str(MEDIA)))
        db.execute("INSERT INTO Movies(Id,Code,Title,CreatedAt,UpdatedAt) VALUES(1000,'KEEP','Unselected fixture','at','at')")
    # Keep the old GLOBAL admission lock shared during real deletions. This
    # reproduces an unrelated image/sync writer; 1.8.1 waited 30s per movie.
    unrelated_writer = open(str(DB) + '.delete-admission', 'a+b')
    fcntl.flock(unrelated_writer, fcntl.LOCK_SH)
    for ids in (list(range(1, 11)), list(range(11, 61))):
        seed(ids)
        start = time.perf_counter()
        task_id, preview = launch(ids)
        samples = []

        def foreground():
            for i in range(10):
                at = time.perf_counter()
                api('/api/videos?limit=10&offset=' + str((i % 2) * 10))
                page_ms = round((time.perf_counter() - at) * 1000, 2)
                write_start = time.perf_counter()
                api('/api/videos/1000/state', {'favorite': bool(i % 2)}, 'PATCH')
                samples.append({'page_ms': page_ms, 'write_ms': round((time.perf_counter() - write_start) * 1000, 2)})
                time.sleep(.025)

        with concurrent.futures.ThreadPoolExecutor(max_workers=1) as pool:
            future = pool.submit(foreground)
            task = wait(task_id)
            future.result()
        assert task['status'] == 'Completed', task
        for item in preview['items']:
            for file in item['files']:
                if file['willDelete']:
                    target = Path(file['path'].replace('/data/', '/fixture-data/', 1))
                    assert not target.exists(), target
        for movie in ids:
            assert (MEDIA / f'TEST-{movie:04}.nfo').is_file()
            assert (IMAGES / f'TEST-{movie:04}.jpg').is_file()
        REPORT['scenarios'].append({'movies': len(ids), 'completion_ms': round((time.perf_counter()-start)*1000, 2),
            'page_plus_write_ms': samples, 'database': verify_db(1)})

    # Shared picture remains, including when it is a registered NFO sidecar.
    seed([100])
    shared = MEDIA / 'TEST-0100.nfo'
    with connection() as db:
        db.execute("INSERT INTO Images(MovieId,ImageType,FilePath,CreatedAt,UpdatedAt) VALUES(1000,'Poster',?,'at','at')", (str(shared),))
    single_start=time.perf_counter()
    task_id, _ = launch([100])
    assert wait(task_id)['status'] == 'Completed'
    REPORT['single_movie_completion_ms']=round((time.perf_counter()-single_start)*1000,2)
    assert shared.exists()
    verify_db(1)
    REPORT['shared_file'] = 'PASS'
    unrelated_writer.close()
    REPORT['unrelated_writer_does_not_block'] = 'PASS'
    assert not list(DB.parent.rglob('movie-delete-LocalMediaManager.db')), 'Quick delete unexpectedly copied entire DB'

    # An actual OS lock on a SELECTED movie must protect its files and records,
    # fail promptly, and allow the SAME durable task to be retried after release.
    seed([103])
    scope_dir = Path(str(DB) + '.delete-scopes')
    scope_dir.mkdir(exist_ok=True)
    scope_path = scope_dir / (hashlib.sha256(b'movie:103').hexdigest().upper() + '.delete-admission')
    with open(scope_path, 'a+b') as selected_writer:
        fcntl.flock(selected_writer, fcntl.LOCK_SH)
        conflict_start = time.perf_counter()
        conflict_task, _ = launch([103])
        assert wait(conflict_task)['status'] == 'Failed'
        elapsed = (time.perf_counter() - conflict_start) * 1000
        assert elapsed < 5000, elapsed
        assert (MEDIA / 'TEST-0103.mp4').is_file()
        verify_db(2)
    api(f'/api/tasks/{conflict_task}/retry', {})
    assert wait(conflict_task)['status'] == 'Completed'
    verify_db(1)
    REPORT['selected_writer_fast_failure_retry_ms'] = round(elapsed, 2)

    seed([104])
    (MEDIA / 'TEST-0104.mp4').unlink()  # Explicitly created isolated fixture only.
    missing_task, _ = launch([104])
    assert wait(missing_task)['status'] == 'Completed'
    verify_db(1)
    REPORT['missing_registered_video'] = 'PASS'

    # Controlled partial failure. Corrupt only a newly-created TEST receipt;
    # never change a target's identity to make a retry succeed.
    seed([101, 102])
    task_id, preview = launch([101, 102])
    api(f'/api/tasks/{task_id}/pause', {})
    target = [f for f in preview['items'][0]['files'] if f['kind'] == 'Video'][-1]
    key = hashlib.sha256(f"{task_id}|{target['path']}|{target['identityTicket']}".encode()).hexdigest()
    area = MEDIA / f'.lmm-delete-task-{task_id}'
    area.mkdir(mode=0o700,exist_ok=True)
    receipt = area / ('.lmm-delete-' + key + '.state')
    assert not receipt.exists()
    receipt.write_text('deliberately invalid TEST receipt')
    api(f'/api/tasks/{task_id}/resume', {})
    task = wait(task_id)
    assert task['status'] == 'CompletedWithErrors', task
    with connection() as db:
        assert db.execute('SELECT COUNT(*) FROM Movies WHERE Id=101').fetchone()[0] == 1
        assert db.execute('SELECT COUNT(*) FROM Movies WHERE Id=102').fetchone()[0] == 0
        assert db.execute('SELECT COUNT(*) FROM DeleteProtections').fetchone()[0] == 1
        try:
            db.execute('DELETE FROM Tasks WHERE Id=?', (task_id,))
            raise AssertionError('Cleanup erased recovery evidence')
        except sqlite3.IntegrityError:
            pass
    receipt.unlink()  # Only the invalid receipt created immediately above.
    api(f'/api/tasks/{task_id}/retry', {})
    assert wait(task_id)['status'] == 'Completed'
    verify_db(1)
    REPORT['partial_failure_retry_and_task_retention'] = 'PASS'

    # Remove only the shared fixture registration/file before a bounded rescan;
    # otherwise it is legitimately rediscovered as a non-video sidecar (ignored).
    scan = api('/api/libraries/1/scan', {'fullScan': True, 'autoSync': False})
    assert wait(scan['taskId'])['status'] == 'Completed'
    verify_db(1)
    REPORT['rescan_no_resurrection'] = 'PASS'
    # Kept sidecars are intentionally scanned later. Unknown files and live
    # shared references never enter the confirmed cleanup list.
    unknown=IMAGES/'UNKNOWN-OWNER.jpg'
    unknown.write_bytes(b'unknown ownership fixture')
    scan=api('/api/orphan-resources/scan',{})
    assert wait(scan['taskId'],poll=1.5,attempts=60)['status']=='Completed'
    confirmed=api('/api/orphan-resources?classification=Confirmed&limit=100&offset=0')
    confirmed_items=list(confirmed['items'])
    for offset in range(100,confirmed['total'],100):
        confirmed_items.extend(api(f'/api/orphan-resources?classification=Confirmed&limit=100&offset={offset}')['items'])
    assert any(item['path']==str(MEDIA/'TEST-0001.nfo') for item in confirmed_items)
    assert any(item['path']=='/data/MediaStorage/TEST-0001.jpg' for item in confirmed_items)
    assert all(item['path']!=str(shared) for item in confirmed_items)
    assert all(item['path']!='/data/MediaStorage/UNKNOWN-OWNER.jpg' for item in confirmed_items)
    preview=api('/api/orphan-resources/preview',{'resourceIds':[item['id'] for item in confirmed_items]})
    begun=time.perf_counter()
    cleanup=api('/api/orphan-resources/execute',{'confirmationToken':preview['confirmationToken'],'confirmCount':len(preview['items'])})
    assert wait(cleanup['taskId'])['status']=='Completed'
    for item in confirmed_items:
        if item['path']:
            assert not Path(item['path'].replace('/data/','/fixture-data/',1)).exists(),item
    assert shared.is_file() and unknown.is_file()
    REPORT['orphan_cleanup']={'status':'PASS','resources':len(confirmed_items),'completion_ms':round((time.perf_counter()-begun)*1000,2),'shared_and_unknown_preserved':True,'database':verify_db(1)}
    REPORT['status'] = 'PASS'


try:
    main()
except BaseException as error:
    REPORT['status'] = 'FAILED'
    REPORT['error'] = str(error)
    raise
finally:
    print(json.dumps(REPORT, ensure_ascii=False), flush=True)
    if DB.is_file():
        (DB.parent / 'delete-fixture-report.json').write_text(json.dumps(REPORT, indent=2, ensure_ascii=False))
