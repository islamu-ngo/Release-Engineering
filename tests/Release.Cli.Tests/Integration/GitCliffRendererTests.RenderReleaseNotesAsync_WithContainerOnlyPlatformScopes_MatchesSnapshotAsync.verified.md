# Release 1.2.0

Sample Community Platform | Release line `1.2.x` | Date `2026-12-14` | Channel `stable` | Previous `v1.1.0`

## Maintainer Summary

Additive platform capabilities and verified container images.

## Community Admin

### Features

- **ticketing**: add offline ticket verification (`9d1588801234`)

## Self-Hoster / Operator

### Configuration Contract Changes

- \[info\] `TICKET_VERIFY_MODE` (key-added): Added optional verification mode key

### Verified Container Images

- **api** (`sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa`)
- `ghcr.io/islamu-ngo/sample-platform-api@sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa`

## Developer / API Integrator

### Contract comparison

Origin: `tag-anchored`. Base: `1111111111111111111111111111111111111111`. Head: `9d1588801234567890abcdef1234567890abcdef`.

- `configuration=compared:1`
- `openapi=compared:1`
- `json-schemas=compared:2` — unchanged

### OpenAPI Contract Evidence

- \[info\] `GET /v1/tickets` (endpoint-added): Added read-only ticket endpoint

## Complete Commit Range

- `9d1588801234`
