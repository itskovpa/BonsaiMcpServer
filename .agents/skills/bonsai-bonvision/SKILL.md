---
name: bonsai-bonvision
description: Design, edit, troubleshoot, and validate Bonsai-rx reactive workflows and BonVision visual stimuli. Use for .bonsai graphs, operator and package selection, stimulus rendering and calibration, experiment synchronization, or the Bonsai MCP server.
---

# Bonsai and BonVision

## Before editing a workflow

1. Establish the workflow file, installed Bonsai version and packages, and the intended devices, display, and clock domains. Reuse an existing workflow or a pinned upstream example when it matches the request. Preserve a project's environment and relative assets.
2. Express the graph as subscriptions to typed event streams. Mark which stream drives each decision or frame, which values are sampled, what completes a trial, and which operators have side effects. Keep software-only edits and validation independent of device activation.
3. Use the connected Bonsai MCP tools when present. Start with `get_status`, `list_bonsai_packages` and `read_workflow`. Inspect the runtime's installed schemas and upstream source before constructing unknown node types, nested graphs, or BonVision IncludeWorkflow attributes.
4. Deserialize and build the graph on the target Bonsai version. Check expected values with finite synthetic inputs. For display or device timing claims, measure the physical output on the intended apparatus.

## Read the relevant reference

- [Bonsai workflow engineering](references/bonsai-workflows.md) covers reactive composition, XML, acquisition, file formats, and debugging.
- [BonVision stimulus engineering](references/bonvision.md) covers exact released operators, rendering, calibration, and visual timing tests.
- [Bonsai MCP and environments](references/mcp-and-environments.md) maps MCP operations to workflow and package tasks, with a reproducible headless check.
- [Upstream source map](references/upstream.md) identifies which repository or package owns an operator and the versions checked for this skill.

## Preserve experiment intent

- A stock-node requirement allows installed Bonsai operators and their ordinary properties. Use expression scripts or custom extensions only within the user's stated boundary. If the requested output operator is unavailable, state the gap and preserve the usable parts of the graph.
- Resolve `UnknownType`, unexpected conversions, and missing embedded workflows by checking assembly identity and dependency versions before rewriting XML.
- Before running existing hardware-connected workflows, inspect their sinks, triggers, initial state and shutdown behavior. Use an isolated copy with synthetic sources and inert outputs for rehearsals. Verify physical displays, clocks, and devices on their actual target configuration before reporting performance or experimental validity.
