#!/usr/bin/env bash
# Builds every file-based app the composite actions run with `dotnet run --file`,
# so a compile or analyzer error fails CI here instead of in a caller's workflow.
set -uo pipefail

cd "$(dirname "$0")/../.."

failed=()
for app in .github/actions/*/*.cs; do
  echo "::group::$app"
  if ! dotnet build "$app"; then
    failed+=("$app")
  fi
  echo "::endgroup::"
done

if ((${#failed[@]})); then
  for app in "${failed[@]}"; do
    echo "::error file=$app::$app does not build"
  done
  exit 1
fi

echo "All action apps build."
