"""Every MenuItem command and every OnGUI of the package must start with the license gate."""
import pathlib
import re

EDITOR = pathlib.Path(__file__).resolve().parents[2] / "packages/com.menoustore.lyricparticlelive/Editor"
MENU = re.compile(r"\[MenuItem\((.*)\)\]\s*\n([^{]*)\{([^;]*;)")
GUI = re.compile(r"void (?:OnGUI|CreateGUI)\(\)\s*\{([^;]*;)")

menus = windows = 0
missing = []
for path in sorted(EDITOR.glob("*.cs")):
    source = path.read_text(encoding="utf-8-sig").replace("\r\n", "\n")
    found = 0
    for args, signature, first in MENU.findall(source):
        found += 1
        if args.rstrip().endswith("true"):  # validate function: only enables or greys out the item
            continue
        menus += 1
        if "LyricLicense.Require()" not in first:
            missing.append(f"{path.name}: {signature.strip()}")
    assert found == source.count("[MenuItem("), f"{path.name}: unrecognised MenuItem layout"
    for first in GUI.findall(source):
        windows += 1
        if "LyricLicense.DrawGate()" not in first:
            missing.append(f"{path.name}: OnGUI")

assert menus and windows, "nothing was checked"
assert not missing, "not gated: " + ", ".join(missing)
print(f"license gates OK: {menus} menu commands, {windows} windows")
