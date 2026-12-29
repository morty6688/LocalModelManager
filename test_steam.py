"""Exercise the compiled Steam scanner against a synthetic secondary library."""
import json
import os
from pathlib import Path
import struct
import subprocess
import tempfile
import unittest

EXE = Path(__file__).parent / "bin/Test/LocalModelManager.exe"


def shard(entries):
    keys = b"appinfo\0common\0type\0config\0launch\0\x30\0executable\0"
    index, data = bytearray(), bytearray()
    for appid, kind, exe in entries:
        def node(key, content):
            return struct.pack("<BI", 0, key) + content + b"\x08"

        def field(key, value):
            return struct.pack("<BI", 1, key) + value.encode() + b"\0"

        block = bytes(20) + node(0, node(1, field(2, kind)) +
                                  node(3, node(4, node(5, field(6, exe))))) + b"\x08"
        index.extend(struct.pack("<III68x", appid, len(data), len(block)))
        data.extend(block)
    return struct.pack("<8I12x", 0x0756442A, 1, 0, 256, len(entries),
                       len(index), 7, len(keys)) + index + keys + data


@unittest.skipUnless(os.name == "nt" and EXE.exists(), "build the Windows test binary first")
class SteamScan(unittest.TestCase):
    def scan(self, root):
        script = """
        $ErrorActionPreference='Stop'
        $a=[Reflection.Assembly]::LoadFrom($env:TEST_MANAGER)
        $m=$a.GetType('SteamGames').GetMethod('Scan')
        $m.Invoke($null,[object[]]@($env:TEST_LIBRARY))|ConvertTo-Json -Compress
        """
        return json.loads(subprocess.check_output(
            ["powershell.exe", "-NoProfile", "-Command", script],
            env=dict(os.environ, TEST_MANAGER=str(EXE.resolve()), TEST_LIBRARY=str(root))))

    def test_install_and_uninstall(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            lib = root / "Second Library"
            apps = lib / "steamapps"
            (root / "steamapps").mkdir()
            (root / "steamapps/libraryfolders.vdf").write_text(
                '"path" ' + json.dumps(str(lib), ensure_ascii=False), encoding="utf8")
            cache = root / "appcache/appinfo"
            cache.mkdir(parents=True)
            (cache / "appinfo_00.vdf").write_bytes(b"truncated")
            (cache / "appinfo_01.vdf").write_bytes(shard([
                (1, "Game", "Game.exe"), (2, "Application", "Game.exe"),
                (3, "Game", "../1/Game.exe"), (4, "Game", "Missing.exe")]))
            for n in range(1, 5):
                folder = apps / "common" / str(n)
                folder.mkdir(parents=True)
                (folder / "Game.exe").touch()
                (apps / f"appmanifest_{n}.acf").write_text(
                    f'"appid" "{n}"\n"installdir" "{n}"\n"StateFlags" "4"\n"name" "Sample"')
            self.assertEqual(self.scan(root), {str(apps / "common/1/Game.exe"): "Sample"})
            (apps / "appmanifest_1.acf").unlink()
            self.assertEqual(self.scan(root), {})
