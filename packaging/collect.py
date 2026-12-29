"""配布環境に使った Python とライブラリのライセンスを同梱する。"""
import importlib.metadata as metadata
from pathlib import Path
import shutil
import sys

out = Path(sys.argv[1]) / "Python"
out.mkdir(parents=True, exist_ok=True)
shutil.copyfile(Path(sys.base_prefix) / "LICENSE.txt", out / "Python.txt")
for dist in metadata.distributions():
    name = dist.metadata["Name"]
    for item in dist.files or ():
        if ".dist-info" not in str(item) or not item.name.upper().startswith(("LICENSE", "NOTICE", "COPYING")):
            continue
        target = out / (name + "-" + dist.version) / item.name
        target.parent.mkdir(exist_ok=True)
        shutil.copyfile(dist.locate_file(item), target)
