#!/usr/bin/env bash
# Sobe a API de inspeção com o modelo simulado. Ctrl+C encerra.
set -e
cd "$(dirname "$0")/.."
dotnet run --project src/InspecaoEpi
