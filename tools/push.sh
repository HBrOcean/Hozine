#!/usr/bin/env bash
set -e
MSG="${1:-update}"
git add -A
git commit -m "$MSG" || echo "Nothing to commit"
git remote remove origin 2>/dev/null || true
git remote add origin https://github.com/HBrOcean/Hozine.git
git push -u origin main --tags
