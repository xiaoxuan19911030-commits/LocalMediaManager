#!/bin/sh
set -eu

# Persistent 20-year local private CA and auto-renewing leaf certificates are
# managed directly by EdgeCertificateManager inside LocalMediaManager.RemoteEdge.
exec dotnet LocalMediaManager.RemoteEdge.dll
