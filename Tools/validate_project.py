"""Read-only Unity file/reference checks; Python standard library only.

This checks structure, not C# compilation or game playability.
"""
import argparse
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
GUID_PATTERN = re.compile(r"\bguid:\s*([0-9a-fA-F]{32})\b")
BUILTIN_GUIDS = {
    "00000000000000000000000000000000",
    "0000000000000000e000000000000000",
    "0000000000000000f000000000000000",
}
IMPORTERS = {
    ".cs": "MonoImporter", ".asmdef": "AssemblyDefinitionImporter",
    ".txt": "TextScriptImporter", ".json": "TextScriptImporter",
    ".prefab": "PrefabImporter", ".mat": "NativeFormatImporter",
    ".unity": "DefaultImporter", ".png": "TextureImporter",
    ".otf": "TrueTypeFontImporter", ".ttf": "TrueTypeFontImporter",
}
SERIALIZED = {".unity", ".prefab", ".mat", ".asset", ".controller", ".anim"}


def resolved_script_guids(root):
    """Resolve only locked UPM scripts from this checkout. Stale caches are not evidence."""
    try:
        packages = root / "Packages"
        declared = json.loads((packages / "manifest.json").read_text(encoding="utf-8-sig"))["dependencies"]
        locked = json.loads((packages / "packages-lock.json").read_text(encoding="utf-8-sig"))["dependencies"]
    except (OSError, ValueError, KeyError, TypeError):
        return
    for name, entry in locked.items():
        if not isinstance(entry, dict) or not re.fullmatch(r"[A-Za-z0-9_.-]+", name):
            continue
        source, version = entry.get("source"), entry.get("version")
        if name == "com.unity.textmeshpro" or not version:
            continue  # TMP_Settings is checked separately, including source-only checkouts.
        if source == "local-tarball" and version == declared.get(name) and name == "com.unity.cloud.gltfast":
            # The checked-in tarball contains the original built-in render pipeline shader.
            import tarfile
            archive = packages / Path(version.removeprefix("file:")).name
            if archive.is_file():
                with tarfile.open(archive, "r:gz") as tar:
                    for shader in tar.getnames():
                        if shader.endswith(".shader") and shader + ".meta" in tar.getnames():
                            match = re.search(rb"^guid:\s*([0-9a-f]{32})\s*$",
                                              tar.extractfile(shader + ".meta").read(), re.M)
                            if match:
                                yield match.group(1).decode()
            continue
        if source == "embedded":
            package = packages / name
        elif source in {"builtin", "registry", "git"} and declared.get(name) == version:
            revision = entry.get("hash", "")[:10] if source == "git" else version
            if not re.fullmatch(r"[A-Za-z0-9_.-]+", revision):
                continue
            package = root / "Library" / "PackageCache" / (name + "@" + revision)
        else:
            continue
        if not (package / "package.json").is_file():
            continue
        descriptor = json.loads((package / "package.json").read_text(encoding="utf-8-sig"))
        if descriptor.get("name") != name or (source == "registry" and descriptor.get("version") != version):
            continue
        for meta in package.rglob("*.cs.meta"):
            if meta.with_suffix("").is_file():
                match = re.search(r"^guid:\s*([0-9a-f]{32})\s*$", meta.read_text(encoding="utf-8-sig"), re.M)
                if match:
                    yield match.group(1)


def check_project(root):
    root = Path(root)
    errors = []
    assets = root / "Assets"
    game = assets / "FirstPersonSokoban"
    required = ["Packages/manifest.json", "Packages/packages-lock.json",
                "ProjectSettings/ProjectVersion.txt", "ProjectSettings/EditorBuildSettings.asset",
                "Assets/FirstPersonSokoban/Scenes/PuzzleScene.unity",
                "Assets/FirstPersonSokoban/Resources/LevelCatalog.json"]
    required += [f"Assets/FirstPersonSokoban/Resources/Prefabs/{name}.prefab"
                 for name in ("Floor", "Wall", "Box", "Goal", "Player")]
    for name in required:
        if not (root / name).is_file():
            errors.append(f"Missing required file: {name}")
    if not assets.is_dir():
        return errors + ["Missing Assets directory"]

    guids = {}
    for path in sorted(assets.rglob("*")):
        if path.name.startswith("."):
            continue
        rel = path.relative_to(root).as_posix()
        if path.suffix == ".meta":
            target = Path(str(path)[:-5])
            if not target.exists():
                errors.append(f"Orphan meta: {rel}")
            text = path.read_text(encoding="utf-8-sig")
            matches = GUID_PATTERN.findall(text)
            if len(matches) != 1:
                errors.append(f"Expected one asset GUID: {rel}")
                continue
            guid = matches[0].lower()
            if guid in BUILTIN_GUIDS:
                errors.append(f"Reserved GUID: {rel}")
            if guid in guids:
                errors.append(f"Duplicate GUID: {rel} and {guids[guid]}")
            else:
                guids[guid] = rel
            importer = "DefaultImporter" if target.is_dir() else IMPORTERS.get(target.suffix)
            if importer and not re.search(rf"^{importer}:\s*$", text, re.M):
                errors.append(f"Wrong importer for {rel}: expected {importer}")
            if target.is_dir() and "folderAsset: yes" not in text:
                errors.append(f"Missing folderAsset flag: {rel}")
        elif not Path(str(path) + ".meta").is_file():
            errors.append(f"Missing meta: {rel}")

    package_guids = set(resolved_script_guids(root))
    sources = list(assets.rglob("*")) + list((root / "ProjectSettings").glob("*"))
    for path in sources:
        if not path.is_file() or path.suffix not in SERIALIZED:
            continue
        for guid in GUID_PATTERN.findall(path.read_text(encoding="utf-8-sig")):
            if guid.lower() not in BUILTIN_GUIDS and guid.lower() not in guids and guid.lower() not in package_guids:
                errors.append(f"Unresolved GUID {guid}: {path.relative_to(root).as_posix()}")

    documents = {}
    json_paths = list(assets.rglob("*.json")) + list(assets.rglob("*.asmdef"))
    json_paths += list((root / "Packages").glob("*.json"))
    names = set()
    for path in json_paths:
        try:
            data = json.loads(path.read_text(encoding="utf-8-sig"))
            documents[path] = data
            if path.suffix == ".asmdef":
                name = data.get("name")
                if not name or name in names:
                    errors.append(f"Missing/duplicate assembly name: {path.relative_to(root)}")
                names.add(name)
        except (ValueError, AttributeError) as exc:
            errors.append(f"Invalid JSON {path.relative_to(root)}: {exc}")

    catalog_path = game / "Resources/LevelCatalog.json"
    catalog = documents.get(catalog_path, {})
    entries = catalog.get("levels", []) if isinstance(catalog, dict) else []
    if not isinstance(entries, list) or not entries:
        errors.append("LevelCatalog requires a nonempty levels array")
        entries = []
    ids, resources = set(), set()
    for entry in entries:
        if not isinstance(entry, dict):
            errors.append("Invalid LevelCatalog entry")
            continue
        resource, identifier = entry.get("resource"), entry.get("id")
        if not isinstance(resource, str) or not re.fullmatch(r"Level[0-9]+", resource):
            errors.append(f"Invalid level resource: {resource!r}")
            continue
        if not isinstance(identifier, str) or not identifier.strip() or identifier in ids:
            errors.append(f"Missing/duplicate stable level id: {identifier!r}")
        if resource in resources:
            errors.append(f"Duplicate catalog resource: {resource}")
        revision = entry.get("revision", 1)
        if isinstance(revision, bool) or not isinstance(revision, int) or revision < 1:
            errors.append(f"Invalid map revision: {resource}: {revision!r}")
        if not entry.get("title"):
            errors.append(f"Missing level title: {resource}")
        ids.add(identifier if isinstance(identifier, str) else "")
        resources.add(resource)
        if not (game / "Resources/Levels" / f"{resource}.txt").is_file():
            errors.append(f"Missing catalog level: {resource}")
    actual = {p.stem for p in (game / "Resources/Levels").glob("Level*.txt")}
    if actual != resources:
        errors.append(f"Catalog/maps mismatch: unlisted={sorted(actual-resources)}, missing={sorted(resources-actual)}")

    settings = root / "ProjectSettings/EditorBuildSettings.asset"
    if settings.is_file():
        text = settings.read_text(encoding="utf-8-sig")
        scenes = re.findall(r"- enabled:\s*(\d+)\s+path:\s*([^\n]+)\s+guid:\s*([0-9a-f]{32})", text)
        expected = "Assets/FirstPersonSokoban/Scenes/PuzzleScene.unity"
        if not any(enabled == "1" and path.strip() == expected for enabled, path, _ in scenes):
            errors.append("PuzzleScene must be enabled in EditorBuildSettings")
        for _, path, guid in scenes:
            meta = root / (path.strip() + ".meta")
            if not meta.is_file() or guid not in GUID_PATTERN.findall(meta.read_text(encoding="utf-8-sig")):
                errors.append(f"Build scene GUID/path mismatch: {path.strip()}")
    return errors


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--project-root", type=Path, default=ROOT)
    args = parser.parse_args(argv)
    errors = check_project(args.project_root)
    for error in errors:
        print(f"[FAIL] {error}")
    if errors:
        print(f"Static integrity failed: {len(errors)} issue(s). No files changed.")
        return 1
    print("[OK] Static file, GUID, importer, JSON, catalog and build-scene checks passed.")
    print("Unity compilation, tests, player build and GUI acceptance remain separate checks.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
