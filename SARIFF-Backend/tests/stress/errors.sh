#!/usr/bin/env bash
# The exceptions the API logged during a stress part, most frequent first.  errors.sh <api-log>
grep -aoE "(System\.OutOfMemoryException|DbUpdateConcurrencyException|PostgresException[^:]*: [0-9A-Z]{5}: .{0,90}|[A-Za-z.]+Exception: .{0,110})" "$1" | sort | uniq -c | sort -rn | head -20 | sed 's/^/          LOG /' || true
