"""SQLite DB를 백업하고 원격 저장소에 올린다.

서비스가 실행 중이어도 SQLite 온라인 백업으로 한 시점의 내용을 복사한다.
백업은 /data/backup에 .db.gz로 남고, 압축을 풀면 그대로 DB 파일로 쓸 수 있다.
"""

import gzip
import os
import shutil
import sqlite3
import subprocess
import sys
from contextlib import closing
from datetime import datetime
from pathlib import Path

DATABASE = Path("/data/youtube-stat-keeper.db")
BACKUP_ROOT = Path("/data/backup")


def copy_database(destination: Path) -> int:
    """DB를 복사하고 손상 여부를 검사한 뒤, 담긴 수집 기록 수를 반환한다."""
    # mode=rw: DB 파일이 없을 때 빈 파일을 새로 만들지 않고 실패하게 한다.
    with (
        closing(sqlite3.connect(f"file:{DATABASE}?mode=rw", uri=True, timeout=30)) as source,
        closing(sqlite3.connect(destination)) as target,
    ):
        source.backup(target)

        result = target.execute("PRAGMA integrity_check").fetchone()[0]
        if result != "ok":
            raise RuntimeError(f"백업한 DB가 손상되었습니다: {result}")

        return target.execute("SELECT COUNT(*) FROM collection_runs").fetchone()[0]


def main() -> None:
    now = datetime.now()
    daily = BACKUP_ROOT / "daily"
    monthly = BACKUP_ROOT / "monthly"
    daily.mkdir(parents=True, exist_ok=True)
    monthly.mkdir(parents=True, exist_ok=True)

    backup = daily / f"{now:%Y%m%d_%H%M%S}.db.gz"
    raw = daily / f"{backup.name}.raw.part"
    compressed = daily / f"{backup.name}.part"

    # 도중에 실패한 파일이 정상 백업으로 남지 않도록, 완성한 뒤에만 정식 이름을 붙인다.
    try:
        runs = copy_database(raw)
        with raw.open("rb") as source, gzip.open(compressed, "wb") as target:
            shutil.copyfileobj(source, target)
        compressed.rename(backup)
    finally:
        for leftover in daily.glob(f"{backup.name}.*part*"):
            leftover.unlink()

    print(f"백업 완료: {backup.name}, 수집 기록 {runs}개, {backup.stat().st_size:,}바이트", flush=True)

    # 그달의 마지막 백업을 월간 백업으로 남긴다.
    monthly_backup = monthly / f"monthly_{now:%Y%m}.db.gz"
    monthly_backup.unlink(missing_ok=True)
    monthly_backup.hardlink_to(backup)

    # 오래된 일간 백업을 지운다. 원격 저장소의 파일은 지우지 않는다.
    keep = max(int(os.environ.get("MAX_DAILY_BACKUPS") or 7), 1)
    for old in sorted(daily.glob("*.db.gz"), reverse=True)[keep:]:
        old.unlink()

    remote = os.environ.get("RCLONE_REMOTE")
    if not remote:
        sys.exit("원격 저장소가 설정되지 않아 업로드하지 못했습니다. 백업이 이 서버에만 있습니다.")

    subprocess.run(
        ["rclone", "copy", str(BACKUP_ROOT), remote, "--config", "/dev/null", "--exclude", "*.part"],
        check=True,
    )
    print("원격 저장소 업로드 완료", flush=True)


if __name__ == "__main__":
    main()
