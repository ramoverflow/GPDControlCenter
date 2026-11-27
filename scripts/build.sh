#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"
mkdir -p .build/tmp .build/dotnet-home artifacts/daemon artifacts/desktop
export TMPDIR="$ROOT/.build/tmp"
export DOTNET_CLI_HOME="$ROOT/.build/dotnet-home"
export DOTNET_NOLOGO=1
dotnet publish src/GPDControl.Daemon/GPDControl.Daemon.csproj -c Release -r linux-x64 -p:PublishAot=true -o artifacts/daemon
dotnet publish src/GPDControl.Desktop/GPDControl.Desktop.csproj -c Release -r linux-x64 -p:PublishAot=true -o artifacts/desktop
rm -f artifacts/daemon/*.dbg artifacts/desktop/*.dbg
echo "Published to artifacts/daemon and artifacts/desktop"
