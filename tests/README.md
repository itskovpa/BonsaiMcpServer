# Published stdio regression suite

The Python suite starts the published MCP server over stdio and writes fixtures
in temporary workspaces. It uses the Python standard library.

Publish the server and run the tests from the repository root.

```powershell
dotnet publish -c Release -o bin/publish
python -m unittest discover -s tests -v
```

If the publish output is elsewhere, set `BONSAI_MCP_PUBLISH_DIR`. To select one
published apphost or DLL directly, set `BONSAI_MCP_SERVER`; DLLs are started
through `dotnet` (or `DOTNET_HOST_PATH`).

The Python tests check that a missing-file `run_workflow` call reports an
error before launching Bonsai. For package and Gallery tests, set
`BONSAI_MCP_PORTABLE_FIXTURE` to an initialized portable Bonsai 2.9.3
directory. The tests copy that runtime and use their own package feed.
