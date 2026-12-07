"""Focused safety and materialization checks for Bonsai Gallery packages."""

from __future__ import annotations

import json
from pathlib import Path
import tempfile
import unittest
import xml.etree.ElementTree as ET
import zipfile

from test_stdio_protocol import (
    ROOT,
    bonsai_package_fixture,
    exchange,
    tool_call,
    tool_json,
    tool_text,
    write_nuget_package,
)


def write_gallery_package(
    feed: Path,
    package_id: str,
    *,
    unsafe_payload: bool = False,
) -> Path:
    namespace = "http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd"
    ET.register_namespace("", namespace)
    package = ET.Element(f"{{{namespace}}}package")
    metadata = ET.SubElement(package, f"{{{namespace}}}metadata")
    ET.SubElement(metadata, f"{{{namespace}}}id").text = package_id
    ET.SubElement(metadata, f"{{{namespace}}}version").text = "1.0.0"
    ET.SubElement(metadata, f"{{{namespace}}}authors").text = "Bonsai MCP Gallery tests"
    ET.SubElement(metadata, f"{{{namespace}}}description").text = "Synthetic Gallery timer workflow"
    ET.SubElement(metadata, f"{{{namespace}}}tags").text = "Bonsai Gallery Synthetic"
    package_types = ET.SubElement(metadata, f"{{{namespace}}}packageTypes")
    ET.SubElement(package_types, f"{{{namespace}}}packageType", {"name": "BonsaiGallery", "version": "0.0"})
    dependencies = ET.SubElement(metadata, f"{{{namespace}}}dependencies")
    ET.SubElement(dependencies, f"{{{namespace}}}dependency", {"id": "Synthetic.GalleryDependency", "version": "[1.0.0]"})

    path = feed / f"{package_id}.1.0.0.nupkg"
    with zipfile.ZipFile(path, "w", compression=zipfile.ZIP_DEFLATED) as archive:
        archive.writestr(f"{package_id}.nuspec", ET.tostring(package, encoding="utf-8", xml_declaration=True))
        archive.writestr("bonsai.json", json.dumps({"version": "2.9.3", "gallery": {"$main": {"path": "Timer.bonsai"}}}))
        archive.writestr("content/Timer.bonsai", "Synthetic example workflow; this test never opens or runs it.\n")
        archive.writestr("content/assets/sample.txt", "Gallery payload asset\n")
        if unsafe_payload:
            archive.writestr("content/../escaped.txt", "must never be written\n")
    return path


class BonsaiGalleryTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        # Fail with the same actionable message as the other published-server tests.
        from test_stdio_protocol import server_command

        server_command()

    def test_gallery_search_import_and_safe_new_workspace_folder(self) -> None:
        gallery_id = "SyntheticGalleryDemo"
        library_id = "SyntheticGalleryDemo.Library"
        dependency_id = "Synthetic.GalleryDependency"

        with tempfile.TemporaryDirectory(dir=ROOT.parent, prefix="bonsai-gallery-") as temp_dir:
            workspace, bonsai_exe, feed = bonsai_package_fixture(temp_dir)
            write_gallery_package(feed, gallery_id)
            write_nuget_package(feed, library_id, "1.0.0", package_type="BonsaiLibrary")
            write_nuget_package(feed, dependency_id, "1.0.0", package_type="Dependency")
            occupied = workspace / "Occupied"
            occupied.mkdir()
            sentinel = occupied / "keep.txt"
            sentinel.write_text("preserve this file\n", encoding="utf-8")
            before_config = (bonsai_exe.parent / "Bonsai.config").read_bytes()

            responses = exchange(workspace, [
                tool_call(1, "search_bonsai_gallery", {
                    "query": "SyntheticGalleryDemo", "source": "SyntheticFeed",
                }),
                tool_call(2, "import_bonsai_gallery_example", {
                    "packageId": gallery_id, "version": "1.0.0",
                    "folderName": "Imported Timer", "source": "SyntheticFeed",
                }),
                tool_call(3, "import_bonsai_gallery_example", {
                    "packageId": gallery_id, "version": "1.0.0",
                    "folderName": "../escaped", "source": "SyntheticFeed",
                }),
                tool_call(4, "import_bonsai_gallery_example", {
                    "packageId": gallery_id, "version": "1.0.0",
                    "folderName": "Occupied", "source": "SyntheticFeed",
                }),
            ], bonsai_exe=bonsai_exe, timeout_seconds=120)

            search = tool_json(responses[1])
            found = {(item.get("id"), str(item.get("version"))) for item in search.get("packages", [])}
            self.assertEqual(found, {(gallery_id, "1.0.0")})

            imported = tool_json(responses[2])
            destination = workspace / "Imported Timer"
            self.assertEqual(imported.get("source"), "SyntheticFeed")
            self.assertEqual(Path(imported["folder"]), destination)
            self.assertEqual(Path(imported["workflow"]), destination / "Imported Timer.bonsai")
            self.assertEqual((destination / "Imported Timer.bonsai").read_text(encoding="utf-8"),
                             "Synthetic example workflow; this test never opens or runs it.\n")
            self.assertEqual((destination / "assets" / "sample.txt").read_text(encoding="utf-8"),
                             "Gallery payload asset\n")
            self.assertFalse(imported.get("dependenciesInstalled"))
            self.assertFalse(imported.get("workflowOpened"))
            dependency = next(
                item for item in imported.get("dependencies", []) if item.get("id") == dependency_id
            )
            self.assertEqual(dependency.get("versionRange"), "[1.0.0, 1.0.0]")

            for response_id in (3, 4):
                self.assertIs(responses[response_id].get("result", {}).get("isError"), True)
            self.assertIn("folder name", tool_text(responses[3]).lower())
            self.assertIn("already exists", tool_text(responses[4]).lower())
            self.assertFalse((workspace.parent / "escaped").exists())
            self.assertEqual(sentinel.read_text(encoding="utf-8"), "preserve this file\n")
            self.assertEqual((bonsai_exe.parent / "Bonsai.config").read_bytes(), before_config)

    def test_gallery_archive_traversal_is_rejected_before_commit(self) -> None:
        package_id = "SyntheticUnsafeGallery"
        with tempfile.TemporaryDirectory(dir=ROOT.parent, prefix="bonsai-gallery-") as temp_dir:
            workspace, bonsai_exe, feed = bonsai_package_fixture(temp_dir)
            write_gallery_package(feed, package_id, unsafe_payload=True)
            responses = exchange(workspace, [
                tool_call(1, "import_bonsai_gallery_example", {
                    "packageId": package_id, "version": "1.0.0",
                    "folderName": "Unsafe Example", "source": "SyntheticFeed",
                }),
            ], bonsai_exe=bonsai_exe, timeout_seconds=120)

            self.assertIs(responses[1].get("result", {}).get("isError"), True)
            self.assertIn("unsafe content path", tool_text(responses[1]).lower())
            self.assertFalse((workspace / "Unsafe Example").exists())
            self.assertFalse((workspace / "escaped.txt").exists())


if __name__ == "__main__":
    unittest.main()
