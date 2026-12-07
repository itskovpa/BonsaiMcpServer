"""Workflow serialization and failed-save regression checks against the published server."""

import ctypes
import json
import os
import tempfile
import unittest
import xml.etree.ElementTree as ET

from test_stdio_protocol import LEGACY_XML, exchange, tool_call, workspace_in

RX = "clr-namespace:Bonsai.Reactive;assembly=Bonsai.Core"
SCRIPT = "clr-namespace:Bonsai.Scripting.Expressions;assembly=Bonsai.Scripting.Expressions"


class WorkflowCompatibilityTests(unittest.TestCase):
    def test_new_workflow_shorthands_and_old_version_preserved(self):
        with tempfile.TemporaryDirectory() as temp_dir:
            workspace = workspace_in(temp_dir)
            (workspace / "old.bonsai").write_text(LEGACY_XML, encoding="utf-8")
            responses = exchange(workspace, [
                tool_call(1, "create_workflow", {"path": "new.bonsai", "namespaces": json.dumps(["scr"])}),
                tool_call(2, "add_node", {"path": "new.bonsai", "nodeType": "Combinator:rx:Timer",
                                           "properties": json.dumps({"DueTime": "PT0S", "Period": "PT1S"})}),
                tool_call(3, "add_node", {"path": "new.bonsai", "nodeType": "scr:ExpressionTransform",
                                           "properties": json.dumps({"Expression": "it + 1"})}),
                tool_call(4, "set_node_property", {"path": "old.bonsai", "nodeIndex": "0",
                                                    "propertyName": "DueTime", "value": "PT1S"}),
            ])
            for response in responses.values():
                self.assertFalse(response.get("result", {}).get("isError"), response)
            new = ET.parse(workspace / "new.bonsai").getroot()
            self.assertEqual(new.attrib["Version"], "2.9.3")
            self.assertEqual(new.find(f".//{{{RX}}}Period").text, "PT1S")
            self.assertEqual(new.find(f".//{{{SCRIPT}}}Expression").text, "it + 1")
            old = ET.parse(workspace / "old.bonsai").getroot()
            self.assertEqual(old.attrib["Version"], "2.4.0")
            self.assertEqual(old.find(f".//{{{RX}}}DueTime").text, "PT1S")

    @unittest.skipUnless(os.name == "nt", "Uses Windows file sharing to make replacement fail")
    def test_failed_replace_preserves_existing_workflow_and_cleans_temp(self):
        with tempfile.TemporaryDirectory() as temp_dir:
            workspace = workspace_in(temp_dir)
            path = workspace / "locked.bonsai"
            path.write_text(LEGACY_XML, encoding="utf-8")
            original = path.read_bytes()
            kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
            kernel32.CreateFileW.argtypes = [ctypes.c_wchar_p, ctypes.c_uint32, ctypes.c_uint32,
                                             ctypes.c_void_p, ctypes.c_uint32, ctypes.c_uint32, ctypes.c_void_p]
            kernel32.CreateFileW.restype = ctypes.c_void_p
            kernel32.CloseHandle.argtypes = [ctypes.c_void_p]
            # Allow the server to read, but deny replacement while the handle is held.
            handle = kernel32.CreateFileW(str(path), 0x80000000, 1, None, 3, 0x80, None)
            if handle == ctypes.c_void_p(-1).value:
                raise ctypes.WinError(ctypes.get_last_error())
            try:
                response = exchange(workspace, [tool_call(1, "set_node_property", {
                    "path": path.name, "nodeIndex": "0", "propertyName": "DueTime", "value": "PT1S"
                })])[1]
            finally:
                kernel32.CloseHandle(handle)
            self.assertTrue(response.get("result", {}).get("isError"), response)
            self.assertEqual(path.read_bytes(), original)
            self.assertEqual(list(workspace.glob(".locked.bonsai.*.tmp")), [])
