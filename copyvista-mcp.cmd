@echo off
rem CopyVista MCP server for Claude Code, Codex and other MCP clients.
rem Runs CopyVista.exe in Node mode (Electron's normal mode cannot read stdin on Windows).
set ELECTRON_RUN_AS_NODE=1
"%~dp0CopyVista.exe" "%~dp0resources\app\src\mcp-server.js" %*
