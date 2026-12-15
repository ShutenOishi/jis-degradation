"""Match GitHub Release asset metadata to the complete local payload."""
import json
from pathlib import Path
import sys
from package import digest

metadata = json.loads(Path(sys.argv[1]).read_text("utf8"))
files = {f.name: f for f in Path(sys.argv[2]).iterdir()}
if not __debug__:
    sys.exit("Assertions required")
assert metadata["isDraft"] == ("--draft" in sys.argv)
assert len(metadata["assets"]) == len(files) == 14
assert all(name.isascii() for name in files), "GitHub Release asset filenames must be ASCII"
for asset in metadata["assets"]:
    path = files.pop(asset["name"])
    assert asset["size"] == path.stat().st_size
    assert asset["state"] == "uploaded"
    if asset.get("digest"):
        assert asset["digest"] == "sha256:" + digest(path)
assert not files
print("Verified GitHub metadata for all 14 assets")
