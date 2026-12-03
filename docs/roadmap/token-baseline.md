# Token baseline

What a model reads from dblens, in bytes: `tools/list` and the answer of each tool on the demo. The block between the markers is written by `TokenBaselineMeasure` (`DBLENS_MEASURE=1 dotnet test --filter Category=Measure`; left out of CI): the demo PostgreSQL is the one configured database (with the demo fallback on, both dialects count as configured and a call must name its dialect), and `DbLens:AllowQueryResults` is on so that all 18 tools are listed. Tokens are bytes / 4, an estimate. Everything outside the markers is written by hand.

<!-- measure:start -->
No answer carries `structuredContent`: the JSON travels once, as text.

## tools/list

| Tool | Description (bytes) | Parameter schema (bytes) |
|---|---:|---:|
| `analyze_denormalization` | 730 | 1109 |
| `analyze_fragmentation` | 663 | 1098 |
| `analyze_indexes` | 455 | 1068 |
| `analyze_table_hygiene` | 462 | 1266 |
| `build_glossary` | 460 | 1347 |
| `certify_query` | 342 | 1019 |
| `check_cascade_paths` | 342 | 1068 |
| `check_migration_safety` | 482 | 936 |
| `compare_ef_model` | 714 | 1287 |
| `explain_query` | 782 | 914 |
| `find_hot_queries` | 655 | 868 |
| `get_schema` | 205 | 1164 |
| `get_table_details` | 283 | 1008 |
| `infer_relationships` | 738 | 1142 |
| `list_certified_queries` | 133 | 703 |
| `ping` | 414 | 777 |
| `query_with_receipt` | 824 | 1235 |
| `scan_gdpr` | 538 | 1233 |
| **18 tools** | **9222** | **19242** |

Total 28464 bytes, about 7116 tokens, every session.

## Answers, default parameters on the demo

| Tool | Bytes | ~Tokens | `null` fields (bytes) | `null` share | `target` (bytes) |
|---|---:|---:|---:|---:|---:|
| `ping` | 459 | 114 | 0 | 0.0% | 140 |
| `get_schema` | 6011 | 1502 | 0 | 0.0% | 140 |
| `get_table_details` | 3839 | 959 | 0 | 0.0% | 140 |
| `analyze_indexes` | 7602 | 1900 | 0 | 0.0% | 140 |
| `analyze_fragmentation` | 2120 | 530 | 0 | 0.0% | 140 |
| `analyze_denormalization` | 10451 | 2612 | 0 | 0.0% | 140 |
| `analyze_table_hygiene` | 3693 | 923 | 0 | 0.0% | 140 |
| `build_glossary` | 10832 | 2708 | 0 | 0.0% | 140 |
| `check_cascade_paths` | 8708 | 2177 | 0 | 0.0% | 140 |
| `check_migration_safety` | 1776 | 444 | 0 | 0.0% | 140 |
| `compare_ef_model` | 8008 | 2002 | 0 | 0.0% | 140 |
| `explain_query` | 2280 | 570 | 0 | 0.0% | 140 |
| `find_hot_queries` | 3401 | 850 | 0 | 0.0% | 140 |
| `infer_relationships` | 6944 | 1736 | 0 | 0.0% | 140 |
| `scan_gdpr` | 12153 | 3038 | 0 | 0.0% | 140 |
| `certify_query` | 471 | 117 | 0 | 0.0% | 140 |
| `list_certified_queries` | 236 | 59 | 0 | 0.0% | 0 |
| `query_with_receipt` | 526 | 131 | 0 | 0.0% | 140 |
| **all** | **89510** | **22377** | **0** | **0.0%** | **2380** |
<!-- measure:end -->

## Line coverage per assembly (baseline of 3 December 2026)

`dotnet test --collect:"XPlat Code Coverage"` on `50c1d23`, both demo databases up, 1409 tests. The simplification must not lower any line: a lower figure is read as a case lost. `dblens-docs` is the assembly of `DbLens.Docs.Cli`; `DbLens.Docs.Mcp` (96 lines, all covered) has since been folded into it.

| Assembly | Lines | Covered | Coverage |
|---|---:|---:|---:|
| `DbLens.Core` | 8167 | 7411 | 90.74% |
| `DbLens.Docs` | 3906 | 3547 | 90.81% |
| `DbLens.EfCore` | 524 | 495 | 94.47% |
| `DbLens.Mcp` | 457 | 407 | 89.06% |
| `DbLens.Postgres` | 290 | 251 | 86.55% |
| `DbLens.SqlServer` | 322 | 299 | 92.86% |
| `dblens-docs` | 101 | 78 | 77.23% |

## What the baseline says

- `tools/list` is 28 KB, about 7,100 tokens, in every session: 9.2 KB of descriptions and 19.2 KB of parameter schemas. `query_with_receipt` takes 2 KB of it (824 + 1235 bytes) and is off unless the operator enables it.
- No answer has a `null` field, and none carries `structuredContent`: the SDK already leaves `null` out and sends the JSON once. Phase 3 of the plan (omit `null`) is therefore not done: there is nothing to omit.
- `target` is 140 bytes in an answer, 2,380 of about 89,000 bytes (2.7 %).

## After phase 2 (`query_with_receipt` listed only when enabled)

By default `tools/list` loses the description (824 bytes) and the parameter schema (1,235 bytes) of `query_with_receipt`: 2,059 bytes, about 515 tokens, 7.2 % of the 28,464 bytes above, in every session. With `DbLens:AllowQueryResults=true` nothing changes. `ToolListingTests` pins both lists (17 and 18 tools), and `tool-surface.json` is untouched: the snapshot builds its own server from the whole assembly.

