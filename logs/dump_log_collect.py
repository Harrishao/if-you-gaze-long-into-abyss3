import re
import shutil
from pathlib import Path
from typing import Optional

# 这是一个日志收集脚本，用于收集从游戏中dump出的对象列表
# 这里写的本机绝对路径，如果有谁fork了这个仓库就手动把它改成你自己的路径吧
SOURCE_LOG = Path(
    r"C:\Users\Harrishao\Apps\dotabyss_x_cl"
    r"\BepInEx\plugins\IfYouGazeLongIntoAbyss3\ui-dumps.log"
)
LOG_NAME_PATTERN = re.compile(r"ui-dumps_(\d{4})\.log")


def collect_log(
    source_path: Path = SOURCE_LOG,
    destination_dir: Optional[Path] = None,
) -> Path:
    if destination_dir is None:
        destination_dir = Path(__file__).resolve().parent

    if not source_path.is_file():
        raise FileNotFoundError(f"Source log does not exist: {source_path}")

    highest_index = 0
    for path in destination_dir.iterdir():
        match = LOG_NAME_PATTERN.fullmatch(path.name)
        if match:
            highest_index = max(highest_index, int(match.group(1)))

    index = highest_index + 1
    with source_path.open("rb") as source_file:
        while index <= 9999:
            destination_path = destination_dir / f"ui-dumps_{index:04d}.log"
            try:
                with destination_path.open("xb") as destination_file:
                    shutil.copyfileobj(source_file, destination_file)
                return destination_path
            except FileExistsError:
                index += 1

    raise RuntimeError("Cannot assign a four-digit log number: all numbers are in use.")


if __name__ == "__main__":
    copied_path = collect_log()
    print(f"Copied UI dump to: {copied_path}")