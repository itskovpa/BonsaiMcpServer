"""Published-process stdio regression tests; standard-library only.

Run after publishing: `dotnet publish -c Release -o bin/publish`, then
`python -m unittest discover -s tests -v`.

Every process gets a temporary workspace. No workflow is started. The
run_workflow error case names a nonexistent file; BonsaiProcess returns before
it can inspect or launch the configured placeholder executable.

Package tests copy the portable runtime fixture from the sibling work folder;
CI can override its source with BONSAI_MCP_PORTABLE_FIXTURE.
"""

from __future__ import annotations

import json
import os
from pathlib import Path
import queue
import shutil
import subprocess
import tempfile
import threading
import time
import unittest
import xml.etree.ElementTree as ET
import zipfile


ROOT = Path(__file__).resolve().parents[1]
MODERN = "2026-07-28"
LEGACY = "2025-11-25"
META_VERSION = "io.modelcontextprotocol/protocolVersion"
META_CLIENT = "io.modelcontextprotocol/clientInfo"
META_CAPS = "io.modelcontextprotocol/clientCapabilities"
META_SERVER = "io.modelcontextprotocol/serverInfo"
EOF = object()

TOOL_NAMES = {
    "run_workflow", "stop_workflow", "get_status", "get_errors", "clear_errors",
    "reload_extensions", "list_extensions", "create_source_node", "create_transform_node",
    "read_extension", "update_extension", "list_custom_nodes", "read_workflow", "get_node",
    "set_node_property", "add_node", "remove_node", "add_edge", "remove_edge",
    "list_workflows", "read_expression_code", "set_expression_code", "create_workflow",
    "create_pipeline", "list_bonsai_packages", "search_bonsai_packages",
    "install_bonsai_package", "update_bonsai_package", "uninstall_bonsai_package",
    "search_bonsai_gallery", "import_bonsai_gallery_example", "open_bonsai_gallery",
}

LEGACY_XML = '''<?xml version="1.0" encoding="utf-8"?>
<WorkflowBuilder Version="2.4.0"
    xmlns="https://bonsai-rx.org/2018/workflow"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
    xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
    xmlns:rx="clr-namespace:Bonsai.Reactive;assembly=Bonsai.Core"
    xmlns:scr="clr-namespace:Bonsai.Scripting;assembly=Bonsai.Scripting">
  <Workflow>
    <Nodes>
      <Expression xsi:type="Combinator">
        <Combinator xsi:type="rx:Timer"><rx:DueTime>PT0.5S</rx:DueTime></Combinator>
      </Expression>
      <Expression xsi:type="scr:ExpressionTransform">
        <scr:Expression>source.Select(x =&gt; x)</scr:Expression>
      </Expression>
    </Nodes>
    <Edges><Edge From="0" To="1" Label="Source1" /></Edges>
  </Workflow>
</WorkflowBuilder>
'''


def server_command() -> list[str]:
    override = os.environ.get("BONSAI_MCP_SERVER")
    if override:
        app = Path(override)
        if not app.is_absolute():
            app = ROOT / app
        candidates = [app]
    else:
        configured_dir = os.environ.get("BONSAI_MCP_PUBLISH_DIR")
        publish_dirs = [Path(configured_dir)] if configured_dir else [
            ROOT / "bin" / "publish",
            ROOT / "bin" / "Release" / "net8.0" / "publish",
        ]
        publish_dirs = [p if p.is_absolute() else ROOT / p for p in publish_dirs]
        candidates = [d / name for d in publish_dirs for name in (
            "BonsaiMcpServer.exe", "BonsaiMcpServer.dll")]
    app = next((p.resolve() for p in candidates if p.is_file()), None)
    if app is None:
        raise RuntimeError(
            "Published server not found; run `dotnet publish -c Release -o bin/publish` "
            "or set BONSAI_MCP_SERVER / BONSAI_MCP_PUBLISH_DIR."
        )
    if app.suffix.lower() == ".dll":
        dotnet = os.environ.get("DOTNET_HOST_PATH") or shutil.which("dotnet")
        if not dotnet:
            raise RuntimeError("dotnet not found; set DOTNET_HOST_PATH to its executable")
        return [dotnet, str(app)]
    return [str(app)]


def modern(request_id: int, method: str, params: dict | None = None, **meta) -> dict:
    name = meta.pop("client_name", "bonsai-mcp-regression")
    version = meta.pop("client_version", "1.0.0")
    protocol = meta.pop("protocol_version", MODERN)
    caps = meta.pop("client_capabilities", {})
    if meta:
        raise TypeError(f"Unknown metadata options: {sorted(meta)}")
    body = dict(params or {})
    body["_meta"] = {
        META_VERSION: protocol,
        META_CLIENT: {"name": name, "version": version},
        META_CAPS: caps,
    }
    return {"jsonrpc": "2.0", "id": request_id, "method": method, "params": body}


def tool_call(request_id: int, name: str, arguments: dict, **meta) -> dict:
    return modern(request_id, "tools/call", {"name": name, "arguments": arguments}, **meta)


def tool_text(response: dict) -> str:
    blocks = response.get("result", {}).get("content", [])
    text = [block.get("text", "") for block in blocks if block.get("type") == "text"]
    if not text:
        raise AssertionError(f"No text content in tool result: {response!r}")
    return "\n".join(text)


def tool_json(response: dict) -> dict:
    result = response.get("result", {})
    if result.get("isError") is True:
        raise AssertionError(f"Tool call failed: {tool_text(response)}")
    try:
        value = json.loads(tool_text(response))
    except json.JSONDecodeError as exc:
        raise AssertionError(f"Tool result is not JSON: {tool_text(response)!r}") from exc
    if not isinstance(value, dict):
        raise AssertionError(f"Expected a JSON object, got {value!r}")
    return value


def workspace_in(temp_dir: str) -> Path:
    path = Path(temp_dir) / "workspace"
    path.mkdir()
    return path


def bonsai_package_fixture(temp_dir: str) -> tuple[Path, Path, Path]:
    """Copy the portable runtime, then point its config at an isolated local feed."""
    workspace = workspace_in(temp_dir)
    configured_runtime = os.environ.get("BONSAI_MCP_PORTABLE_FIXTURE")
    source_runtime = Path(configured_runtime) if configured_runtime else (
        ROOT.parent / "bonsai-runtime" / "portable"
    )
    if not source_runtime.is_absolute():
        source_runtime = ROOT / source_runtime
    source_runtime = source_runtime.resolve()
    runtime = workspace / "portable"
    if not source_runtime.is_dir():
        if configured_runtime:
            raise RuntimeError(f"Portable Bonsai fixture not found: {source_runtime}")
        raise unittest.SkipTest("Set BONSAI_MCP_PORTABLE_FIXTURE to an initialized portable Bonsai folder.")
    shutil.copytree(source_runtime, runtime)

    feed = workspace / "SyntheticFeed"
    feed.mkdir()
    config = ET.Element("configuration")
    sources = ET.SubElement(config, "packageSources")
    ET.SubElement(sources, "clear")
    ET.SubElement(sources, "add", {"key": "SyntheticFeed", "value": str(feed.resolve())})
    disabled = ET.SubElement(config, "disabledPackageSources")
    ET.SubElement(disabled, "clear")
    ET.ElementTree(config).write(
        runtime / "NuGet.config", encoding="utf-8", xml_declaration=True,
    )
    return workspace, runtime / "Bonsai.exe", feed


def write_nuget_package(
    feed: Path,
    package_id: str,
    version: str,
    *,
    package_type: str,
    dependency: tuple[str, str] | None = None,
    requires_license_acceptance: bool = False,
) -> Path:
    """Write a minimal local nupkg with only package metadata and a text payload."""
    namespace = "http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd"
    ET.register_namespace("", namespace)
    package = ET.Element(f"{{{namespace}}}package")
    metadata = ET.SubElement(package, f"{{{namespace}}}metadata")
    ET.SubElement(metadata, f"{{{namespace}}}id").text = package_id
    ET.SubElement(metadata, f"{{{namespace}}}version").text = version
    ET.SubElement(metadata, f"{{{namespace}}}authors").text = "Bonsai MCP regression tests"
    ET.SubElement(metadata, f"{{{namespace}}}description").text = (
        "Synthetic local package for Bonsai MCP regression tests."
    )
    ET.SubElement(metadata, f"{{{namespace}}}tags").text = "Bonsai Synthetic"
    if requires_license_acceptance:
        ET.SubElement(metadata, f"{{{namespace}}}requireLicenseAcceptance").text = "true"
        ET.SubElement(metadata, f"{{{namespace}}}licenseUrl").text = (
            "https://opensource.org/licenses/MIT"
        )
    types = ET.SubElement(metadata, f"{{{namespace}}}packageTypes")
    ET.SubElement(types, f"{{{namespace}}}packageType", {"name": package_type})
    if dependency:
        dependencies = ET.SubElement(metadata, f"{{{namespace}}}dependencies")
        ET.SubElement(dependencies, f"{{{namespace}}}dependency", {
            "id": dependency[0], "version": f"[{dependency[1]}]",
        })

    path = feed / f"{package_id}.{version}.nupkg"
    with zipfile.ZipFile(path, "w", compression=zipfile.ZIP_DEFLATED) as archive:
        archive.writestr(f"{package_id}.nuspec", ET.tostring(package, encoding="utf-8", xml_declaration=True))
        archive.writestr(f"content/{package_id}.txt", "Synthetic test payload.\n")
    return path


def exchange(
    workspace: Path,
    requests: list[dict],
    *,
    bonsai_exe: Path | None = None,
    timeout_seconds: int = 15,
) -> dict[int | str, dict]:
    """Send one request, wait for its response, then send the next request."""
    env = os.environ.copy()
    env["BONSAI_WORKSPACE"] = str(workspace)
    env["BONSAI_EXE"] = str(bonsai_exe or workspace / "never-launched-bonsai.exe")
    process = subprocess.Popen(
        server_command(), cwd=workspace, env=env, stdin=subprocess.PIPE,
        stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, encoding="utf-8", bufsize=1,
    )
    output: queue.Queue[str | object] = queue.Queue()
    stderr_parts: list[str] = []

    def read_stdout() -> None:
        assert process.stdout is not None
        for line in process.stdout:
            output.put(line.rstrip("\r\n"))
        output.put(EOF)

    def read_stderr() -> None:
        assert process.stderr is not None
        for chunk in iter(lambda: process.stderr.read(4096), ""):
            stderr_parts.append(chunk)

    stdout_thread = threading.Thread(target=read_stdout, daemon=True)
    stderr_thread = threading.Thread(target=read_stderr, daemon=True)
    stdout_thread.start()
    stderr_thread.start()

    responses: dict[int | str, dict] = {}
    try:
        assert process.stdin is not None
        for request in requests:
            process.stdin.write(json.dumps(request, separators=(",", ":"), ensure_ascii=False) + "\n")
            process.stdin.flush()
            if "id" not in request:  # JSON-RPC notification; no response is expected.
                continue

            wanted_id = request["id"]
            deadline = time.monotonic() + timeout_seconds
            while wanted_id not in responses:
                remaining = deadline - time.monotonic()
                if remaining <= 0:
                    raise AssertionError(
                        f"Timed out waiting for response id {wanted_id}; "
                        f"stderr:\n{''.join(stderr_parts)}"
                    )
                try:
                    line = output.get(timeout=remaining)
                except queue.Empty as exc:
                    raise AssertionError(
                        f"Timed out waiting for response id {wanted_id}; "
                        f"stderr:\n{''.join(stderr_parts)}"
                    ) from exc
                if line is EOF:
                    raise AssertionError(
                        f"Server closed stdout before response id {wanted_id}; "
                        f"stderr:\n{''.join(stderr_parts)}"
                    )
                assert isinstance(line, str)
                try:
                    message = json.loads(line.lstrip("\ufeff"))
                except json.JSONDecodeError as exc:
                    raise AssertionError(f"Non-JSON stdout line: {line!r}") from exc
                if not isinstance(message, dict) or message.get("jsonrpc") != "2.0":
                    raise AssertionError(f"Non-JSON-RPC stdout message: {message!r}")
                if "id" in message:
                    responses[message["id"]] = message

        process.stdin.close()
        try:
            return_code = process.wait(timeout=8)
        except subprocess.TimeoutExpired as exc:
            process.kill()
            process.wait(timeout=3)
            raise AssertionError("Server did not stop after stdin closed") from exc

        stdout_thread.join(timeout=3)
        stderr_thread.join(timeout=3)
        while not output.empty():
            line = output.get_nowait()
            if line is not EOF:
                assert isinstance(line, str)
                try:
                    message = json.loads(line.lstrip("\ufeff"))
                except json.JSONDecodeError as exc:
                    raise AssertionError(f"Non-JSON stdout line: {line!r}") from exc
                if not isinstance(message, dict) or message.get("jsonrpc") != "2.0":
                    raise AssertionError(f"Non-JSON-RPC stdout message: {message!r}")
                if "id" in message:
                    responses[message["id"]] = message

        expected = {request["id"] for request in requests if "id" in request}
        if responses.keys() != expected:
            raise AssertionError(f"Expected response ids {expected}, got {set(responses)}")
        if return_code != 0:
            raise AssertionError(f"Server exited {return_code}: {''.join(stderr_parts)}")
        return responses
    finally:
        if process.poll() is None:
            process.kill()
            process.wait(timeout=3)
        if process.stdin and not process.stdin.closed:
            process.stdin.close()
        stdout_thread.join(timeout=3)
        stderr_thread.join(timeout=3)
        if process.stdout and not process.stdout.closed:
            process.stdout.close()
        if process.stderr and not process.stderr.closed:
            process.stderr.close()


class PublishedStdioTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        server_command()  # Fail early with publish instructions if the artifact is absent.

    def test_2026_discovery_and_tool_catalog_schema(self) -> None:
        with tempfile.TemporaryDirectory() as temp_dir:
            responses = exchange(workspace_in(temp_dir), [
                modern(1, "server/discover"), modern(2, "tools/list"),
            ])

        discover = responses[1]["result"]
        self.assertEqual(discover.get("resultType"), "complete")
        self.assertIn(MODERN, discover.get("supportedVersions", []))
        self.assertIsInstance(discover.get("capabilities", {}).get("tools"), dict)
        server_info = discover.get("_meta", {}).get(META_SERVER)
        self.assertTrue(server_info.get("name"))
        self.assertTrue(server_info.get("version"))

        tools = responses[2]["result"].get("tools", [])
        by_name = {tool["name"]: tool for tool in tools}
        self.assertEqual(set(by_name), TOOL_NAMES)
        for name, tool in by_name.items():
            self.assertTrue(tool.get("description"), name)
            schema = tool.get("inputSchema", {})
            self.assertEqual(schema.get("type"), "object", name)
            self.assertIsInstance(schema.get("properties", {}), dict, name)

        checks = [
            ("read_workflow", "path", "string", True),
            ("read_workflow", "depth", "integer", False),
            ("set_node_property", "nodeIndex", "string", True),
            ("create_pipeline", "nodes", "string", True),
            ("create_pipeline", "createFile", "boolean", False),
            ("read_extension", "name", "string", True),
            ("update_extension", "newCode", "string", True),
            ("search_bonsai_packages", "query", "string", True),
            ("search_bonsai_packages", "source", "string", False),
            ("search_bonsai_packages", "includePrerelease", "boolean", False),
            ("search_bonsai_packages", "limit", "integer", False),
            ("install_bonsai_package", "packageId", "string", True),
            ("install_bonsai_package", "version", "string", True),
            ("install_bonsai_package", "acceptLicense", "boolean", False),
            ("update_bonsai_package", "packageId", "string", True),
            ("update_bonsai_package", "version", "string", True),
            ("update_bonsai_package", "acceptLicense", "boolean", False),
            ("uninstall_bonsai_package", "packageId", "string", True),
            ("search_bonsai_gallery", "query", "string", True),
            ("search_bonsai_gallery", "source", "string", False),
            ("search_bonsai_gallery", "includePrerelease", "boolean", False),
            ("search_bonsai_gallery", "limit", "integer", False),
            ("import_bonsai_gallery_example", "packageId", "string", True),
            ("import_bonsai_gallery_example", "version", "string", True),
            ("import_bonsai_gallery_example", "folderName", "string", True),
            ("import_bonsai_gallery_example", "source", "string", False),
        ]
        for tool_name, param, json_type, required in checks:
            schema = by_name[tool_name]["inputSchema"]
            actual_type = schema["properties"][param].get("type")
            if isinstance(actual_type, list):
                self.assertIn(json_type, actual_type, (tool_name, param))
            else:
                self.assertEqual(actual_type, json_type, (tool_name, param))
            self.assertEqual(param in schema.get("required", []), required)

    def test_2026_calls_need_no_discovery_and_check_version_per_request(self) -> None:
        with tempfile.TemporaryDirectory() as temp_dir:
            workspace = workspace_in(temp_dir)
            (workspace / "Legacy.bonsai").write_text(LEGACY_XML, encoding="utf-8")
            responses = exchange(workspace, [
                tool_call(1, "get_status", {}, client_name="client-one"),
                tool_call(2, "read_workflow", {"path": "Legacy.bonsai"},
                          client_name="client-two", client_capabilities={"extensions": {}}),
                tool_call(3, "get_status", {}, protocol_version="1900-01-01"),
                tool_call(4, "get_status", {}, client_name="client-four"),
            ])

        self.assertIn("State: Stopped", tool_text(responses[1]))
        self.assertEqual(len(json.loads(tool_text(responses[2]))["nodes"]), 2)
        error = responses[3].get("error", {})
        self.assertEqual(error.get("code"), -32022)
        self.assertEqual(error.get("data", {}).get("requested"), "1900-01-01")
        self.assertIn(MODERN, error.get("data", {}).get("supported", []))
        self.assertIn("State: Stopped", tool_text(responses[4]))

    def test_2025_initialize_compatibility(self) -> None:
        with tempfile.TemporaryDirectory() as temp_dir:
            workspace = workspace_in(temp_dir)
            (workspace / "Legacy.bonsai").write_text(LEGACY_XML, encoding="utf-8")
            responses = exchange(workspace, [
                {"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {
                    "protocolVersion": LEGACY, "capabilities": {},
                    "clientInfo": {"name": "legacy-regression", "version": "1.0.0"},
                }},
                {"jsonrpc": "2.0", "method": "notifications/initialized"},
                {"jsonrpc": "2.0", "id": 2, "method": "tools/list", "params": {}},
                {"jsonrpc": "2.0", "id": 3, "method": "tools/call", "params": {
                    "name": "read_workflow", "arguments": {"path": "Legacy.bonsai"},
                }},
            ])

        self.assertEqual(responses[1]["result"].get("protocolVersion"), LEGACY)
        self.assertEqual({tool["name"] for tool in responses[2]["result"]["tools"]}, TOOL_NAMES)
        graph = json.loads(tool_text(responses[3]))
        self.assertEqual(graph["nodes"][0]["combinatorType"], "rx:Timer")
        self.assertEqual(graph["edges"], [{"from": 0, "to": 1, "label": "Source1"}])

    def test_graph_extension_and_generated_workflows_persist_in_temp_workspace(self) -> None:
        with tempfile.TemporaryDirectory() as temp_dir:
            workspace = workspace_in(temp_dir)
            legacy_path = workspace / "Legacy.bonsai"
            legacy_path.write_text(LEGACY_XML, encoding="utf-8")
            extensions = workspace / "Extensions"
            extensions.mkdir()
            extension_path = extensions / "SyntheticNode.cs"
            extension_path.write_text("// fixture\nclass SyntheticNode {}\n", encoding="utf-8")
            responses = exchange(workspace, [
                tool_call(1, "read_workflow", {"path": "Legacy.bonsai"}),
                tool_call(2, "set_node_property", {"path": "Legacy.bonsai", "nodeIndex": "0",
                          "propertyName": "DueTime", "value": "PT1S"}),
                tool_call(3, "read_expression_code", {"path": "Legacy.bonsai", "nodeIndex": "1"}),
                tool_call(4, "set_expression_code", {"path": "Legacy.bonsai", "nodeIndex": "1",
                          "code": "source.Select(x => x + 1)"}),
                tool_call(5, "list_extensions", {}),
                tool_call(6, "read_extension", {"name": "SyntheticNode"}),
                tool_call(7, "update_extension", {"name": "SyntheticNode",
                          "newCode": "// updated\nclass SyntheticNode {}\n"}),
                tool_call(8, "create_pipeline", {"path": "GeneratedPipeline.bonsai", "nodes": json.dumps([
                    {"type": "Combinator:rx:Timer", "properties": {"DueTime": "PT0.25S"}},
                    {"type": "Combinator:rx:Timer", "properties": {"DueTime": "PT0.5S"}},
                ])}),
                tool_call(9, "create_workflow", {"path": "GeneratedEmpty.bonsai", "namespaces": "[\"rx\"]"}),
                tool_call(10, "read_workflow", {"path": "GeneratedPipeline.bonsai"}),
                tool_call(11, "read_workflow", {"path": "GeneratedEmpty.bonsai"}),
            ])

            self.assertEqual(len(json.loads(tool_text(responses[1]))["nodes"]), 2)
            self.assertIn("Updated property 'DueTime'", tool_text(responses[2]))
            self.assertIn("source.Select(x => x)", tool_text(responses[3]))
            self.assertIn("Updated expression code", tool_text(responses[4]))
            self.assertIn("SyntheticNode.cs", tool_text(responses[5]))
            self.assertIn("// fixture", tool_text(responses[6]))
            self.assertIn("Updated extension", tool_text(responses[7]))
            self.assertIn("Created pipeline", tool_text(responses[8]))
            self.assertIn("Created workflow", tool_text(responses[9]))

            graph = json.loads(tool_text(responses[10]))
            self.assertEqual(len(graph["nodes"]), 2)
            self.assertEqual(len(graph["edges"]), 1)
            self.assertEqual(graph["nodes"][0]["combinatorType"], "rx:Timer")
            self.assertEqual(graph["nodes"][0]["properties"]["DueTime"], "PT0.25S")
            self.assertEqual(json.loads(tool_text(responses[11]))["nodes"], [])

            ns = {"wf": "https://bonsai-rx.org/2018/workflow"}
            old_xml = ET.parse(legacy_path).getroot()
            due_time = old_xml.find(".//{clr-namespace:Bonsai.Reactive;assembly=Bonsai.Core}DueTime")
            code = old_xml.find(".//{clr-namespace:Bonsai.Scripting;assembly=Bonsai.Scripting}Expression")
            self.assertEqual(due_time.text, "PT1S")
            self.assertEqual(code.text, "source.Select(x => x + 1)")
            self.assertEqual(extension_path.read_text(encoding="utf-8"), "// updated\nclass SyntheticNode {}\n")

            generated_path = workspace / "GeneratedPipeline.bonsai"
            generated_root = ET.parse(generated_path).getroot()
            self.assertTrue(generated_root.attrib.get("Version"))  # accepts current generator default
            self.assertEqual(len(generated_root.findall("./wf:Workflow/wf:Nodes/wf:Expression", ns)), 2)
            self.assertIn(b"xmlns:rx=", generated_path.read_bytes())
            self.assertTrue(ET.parse(workspace / "GeneratedEmpty.bonsai").getroot().attrib.get("Version"))

    def test_tool_execution_and_protocol_errors_are_distinct(self) -> None:
        with tempfile.TemporaryDirectory() as temp_dir:
            responses = exchange(workspace_in(temp_dir), [
                tool_call(1, "run_workflow", {"path": "missing.bonsai", "noEditor": True}),
                tool_call(2, "unknown_test_tool", {}),
            ])
        result = responses[1].get("result", {})
        self.assertIs(result.get("isError"), True)
        self.assertIn("Workflow file not found", tool_text(responses[1]))
        error = responses[2].get("error", {})
        self.assertEqual(error.get("code"), -32602)
        self.assertIn("Unknown tool", error.get("message", ""))
        self.assertNotIn("result", responses[2])


class BonsaiPackageManagementTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        server_command()

    def test_package_tools_use_local_feed_and_persist_exact_versions(self) -> None:
        package_id = "Synthetic.BonsaiLibrary"
        dependency_id = "Synthetic.BonsaiHelper"
        licensed_id = "Synthetic.LicensedLibrary"
        # Bonsai's .NET Framework assemblies must load from a normal local
        # checkout path; the OS temp directory may be redirected to a sandbox.
        with tempfile.TemporaryDirectory(dir=ROOT.parent, prefix="bonsai-package-") as temp_dir:
            workspace, bonsai_exe, feed = bonsai_package_fixture(temp_dir)
            write_nuget_package(feed, dependency_id, "1.0.0", package_type="Dependency")
            write_nuget_package(feed, dependency_id, "2.0.0", package_type="Dependency")
            write_nuget_package(
                feed, package_id, "1.0.0", package_type="BonsaiLibrary",
                dependency=(dependency_id, "1.0.0"),
            )
            write_nuget_package(
                feed, package_id, "1.1.0", package_type="BonsaiLibrary",
                dependency=(dependency_id, "2.0.0"),
            )
            write_nuget_package(
                feed, licensed_id, "1.0.0", package_type="BonsaiLibrary",
                requires_license_acceptance=True,
            )

            config_path = bonsai_exe.parent / "Bonsai.config"

            def configured_version(target_id: str) -> str | None:
                root = ET.parse(config_path).getroot()
                for package in root.iter():
                    local_name = package.tag.rsplit("}", 1)[-1]
                    attributes = {key.casefold(): value for key, value in package.attrib.items()}
                    if local_name.casefold() == "package" and attributes.get("id", "").casefold() == target_id.casefold():
                        return attributes.get("version")
                return None

            def package_pairs(result: dict) -> set[tuple[str, str]]:
                return {
                    (package.get("id"), str(package.get("version")))
                    for package in result.get("packages", [])
                }

            def call(tool_name: str, arguments: dict) -> tuple[str, dict]:
                return tool_name, arguments

            def run(requests: list[tuple[str, dict]]) -> dict[int | str, dict]:
                numbered = [
                    tool_call(index, tool_name, arguments)
                    for index, (tool_name, arguments) in enumerate(requests, start=1)
                ]
                return exchange(workspace, numbered, bonsai_exe=bonsai_exe, timeout_seconds=120)

            initial = run([
                call("list_bonsai_packages", {}),
                call("search_bonsai_packages", {"query": package_id, "source": "SyntheticFeed"}),
                # Exact versions are required; neither install nor update may fall back.
                call("install_bonsai_package", {
                    "packageId": package_id, "version": "9.9.9",
                }),
                call("install_bonsai_package", {
                    "packageId": "Synthetic.Missing", "version": "1.0.0",
                }),
                call("list_bonsai_packages", {}),
            ])
            self.assertIn(("Bonsai", "2.9.3"), package_pairs(tool_json(initial[1])))
            search = tool_json(initial[1 + 1])
            search_matches = {
                (package.get("id"), str(package.get("version")))
                for package in search.get("packages", [])
            }
            self.assertEqual(search_matches, {(package_id, "1.1.0")})
            source_data = json.dumps({
                "sources": search.get("sources"),
                "packageSources": [package.get("source") for package in search.get("packages", [])],
            })
            self.assertTrue("SyntheticFeed" in source_data or str(feed) in source_data)
            self.assertIs(initial[3].get("result", {}).get("isError"), True)
            self.assertIs(initial[4].get("result", {}).get("isError"), True)
            self.assertNotIn((package_id, "1.0.0"), package_pairs(tool_json(initial[5])))
            self.assertIsNone(configured_version(package_id))

            installed = run([
                call("install_bonsai_package", {
                    "packageId": package_id, "version": "1.0.0",
                }),
                call("list_bonsai_packages", {}),
            ])
            self.assertEqual(tool_json(installed[1]).get("status"), "installed")
            installed_packages = tool_json(installed[1 + 1])
            self.assertIn((package_id, "1.0.0"), package_pairs(installed_packages))
            self.assertIn((dependency_id, "1.0.0"), package_pairs(installed_packages))
            self.assertEqual(configured_version(package_id), "1.0.0")
            self.assertEqual(configured_version(dependency_id), "1.0.0")

            failed_update = run([
                call("update_bonsai_package", {
                    "packageId": package_id, "version": "9.9.9",
                }),
                call("list_bonsai_packages", {}),
            ])
            self.assertIs(failed_update[1].get("result", {}).get("isError"), True)
            self.assertIn((package_id, "1.0.0"), package_pairs(tool_json(failed_update[2])))
            self.assertEqual(configured_version(package_id), "1.0.0")
            self.assertEqual(configured_version(dependency_id), "1.0.0")

            updated = run([
                call("update_bonsai_package", {
                    "packageId": package_id, "version": "1.1.0",
                }),
                call("list_bonsai_packages", {}),
            ])
            self.assertEqual(tool_json(updated[1]).get("status"), "updated")
            updated_packages = tool_json(updated[2])
            self.assertIn((package_id, "1.1.0"), package_pairs(updated_packages))
            self.assertIn((dependency_id, "2.0.0"), package_pairs(updated_packages))
            self.assertEqual(configured_version(package_id), "1.1.0")
            self.assertEqual(configured_version(dependency_id), "2.0.0")

            uninstalled = run([
                call("uninstall_bonsai_package", {"packageId": package_id}),
                call("list_bonsai_packages", {}),
            ])
            self.assertEqual(tool_json(uninstalled[1]).get("status"), "uninstalled")
            self.assertNotIn((package_id, "1.1.0"), package_pairs(tool_json(uninstalled[2])))
            self.assertIsNone(configured_version(package_id))

            rejected_license = run([
                call("install_bonsai_package", {
                    "packageId": licensed_id, "version": "1.0.0",
                }),
                call("list_bonsai_packages", {}),
            ])
            self.assertIs(rejected_license[1].get("result", {}).get("isError"), True)
            self.assertNotIn((licensed_id, "1.0.0"), package_pairs(tool_json(rejected_license[2])))
            self.assertIsNone(configured_version(licensed_id))

            accepted_license = run([
                call("install_bonsai_package", {
                    "packageId": licensed_id, "version": "1.0.0", "acceptLicense": True,
                }),
                call("list_bonsai_packages", {}),
            ])
            self.assertEqual(tool_json(accepted_license[1]).get("status"), "installed")
            self.assertIn((licensed_id, "1.0.0"), package_pairs(tool_json(accepted_license[2])))
            self.assertEqual(configured_version(licensed_id), "1.0.0")

            removed_license = run([
                call("uninstall_bonsai_package", {"packageId": licensed_id}),
                call("list_bonsai_packages", {}),
            ])
            self.assertEqual(tool_json(removed_license[1]).get("status"), "uninstalled")
            self.assertNotIn((licensed_id, "1.0.0"), package_pairs(tool_json(removed_license[2])))
            self.assertIsNone(configured_version(licensed_id))


if __name__ == "__main__":
    unittest.main()
