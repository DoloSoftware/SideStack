# SideStack

SideStack is a .NET 10 facade deployment that preserves a ServiceStack-shaped HTTP contract while forwarding requests to a ServiceStack-free Web API.

It is intended to run as its own deployment so it can scale independently from the downstream Web API.

## What it does

SideStack currently provides the core facade foundation:

- loads a ServiceStack Swagger document at startup
- loads a target Web API OpenAPI document at startup
- normalizes Swagger 1.2, OpenAPI 2.0, and target OpenAPI 3.0 into one internal model
- analyzes compatibility and builds an in-memory mapping cache for the pod lifetime
- refuses readiness when hard incompatibilities are found
- forwards compatible requests to the downstream API
- applies obvious request/response transformations such as:
  - query/header renames
  - JSON property renames
  - legacy response shaping
  - `ResponseStatus` population for downstream error responses

## Runtime endpoints

- `GET /healthz` - process health
- `GET /readyz` - startup compatibility readiness
- `GET /` - simple process/status summary

Ingress is expected to strip `/sidecars/servicestack` before traffic reaches SideStack, so SideStack itself operates on root-relative paths.

## Container image and CI

The repo includes:

- `Dockerfile` for building the production image
- `.github/workflows/build-and-publish.yml` for CI/CD
- `charts/sidestack` for deployment

The GitHub Actions workflow:

1. runs on `kubehaus-builders`
2. restores and tests the solution
3. lints the Helm chart
4. publishes the image to GHCR on `main`, tags, and manual dispatch

Published image:

- `ghcr.io/dolosoftware/sidestack`

## Configuration

Configuration is bound from the `SideStack` section.

### appsettings shape

```json
{
  "SideStack": {
    "ServiceStackDocument": {
      "FilePath": "",
      "Url": ""
    },
    "TargetWebApiDocument": {
      "FilePath": "",
      "Url": ""
    },
    "Downstream": {
      "IngressBaseUrl": "",
      "ServiceBaseUrl": "",
      "TimeoutSeconds": 100
    },
    "Overrides": []
  }
}
```

### Environment variable shape

```text
SideStack__ServiceStackDocument__FilePath
SideStack__ServiceStackDocument__Url
SideStack__TargetWebApiDocument__FilePath
SideStack__TargetWebApiDocument__Url
SideStack__Downstream__IngressBaseUrl
SideStack__Downstream__ServiceBaseUrl
SideStack__Downstream__TimeoutSeconds
SideStack__Overrides__0__LegacyOperationId
SideStack__Overrides__0__TargetOperationId
SideStack__Overrides__0__RequestParameterMappings__include_archived
SideStack__Overrides__0__RequestBodyPropertyMappings__payload_name
SideStack__Overrides__0__ResponseBodyPropertyMappings__order_total
```

### Minimal explicit overrides

Use overrides only for edge cases that are not safely inferable from the two API documents.

```json
{
  "SideStack": {
    "Overrides": [
      {
        "LegacyOperationId": "SyncReport",
        "TargetOperationId": "Reports_Sync",
        "RequestParameterMappings": {
          "include_archived": "historyMode"
        },
        "RequestBodyPropertyMappings": {
          "payload_name": "displayLabel"
        },
        "ResponseBodyPropertyMappings": {
          "order_total": "grandTotal"
        }
      }
    ]
  }
}
```

This override model is intentionally narrow:

- choose the target operation explicitly when needed
- rename request parameters for non-obvious matches
- rename request body properties for non-obvious matches
- rename response body properties for non-obvious matches

## Local development

`appsettings.Development.json` includes a sample local configuration shape. Update it or use environment variables to point at:

1. a ServiceStack Swagger fixture or real legacy document
2. a target Web API OpenAPI document
3. a downstream base URL

Run:

```powershell
dotnet run --project src\SideStack
```

Run tests:

```powershell
dotnet test SideStack.sln
```

## Kubernetes / Helm example

Consumers should deploy SideStack as a separate deployment by using the Helm chart at `charts/sidestack`.

The chart renders `templates/sidestack.yaml`, which includes:

- a `Service`
- a `Deployment`
- health and readiness probes
- `SideStack__...` environment variables derived from chart values

Use either the downstream ingress/base URL or the Kubernetes service address.

```yaml
replicaCount: 2

image:
  repository: ghcr.io/dolosoftware/sidestack
  tag: latest

sidestack:
  serviceStackDocument:
    url: http://legacy-api/swagger.json
  targetWebApiDocument:
    url: http://modern-api/openapi/v1.json
  downstream:
    serviceBaseUrl: http://modern-api.default.svc.cluster.local
    timeoutSeconds: 100
  overrides:
    - legacyOperationId: SyncReport
      targetOperationId: Reports_Sync
      requestParameterMappings:
        include_archived: historyMode
      requestBodyPropertyMappings:
        payload_name: displayLabel
      responseBodyPropertyMappings:
        order_total: grandTotal
```

If ingress is used instead of the service address, set `sidestack.downstream.ingressBaseUrl` instead.

Render or install the chart with:

```powershell
helm template sidestack charts/sidestack
```

## Troubleshooting

### `/readyz` returns 503

Common causes:

- the ServiceStack document path/URL is missing or invalid
- the target OpenAPI document path/URL is missing or invalid
- the two contracts have hard incompatibilities

Check the startup summary in the logs and confirm the configured document sources are reachable.

### Requests return 404

Common causes:

- ingress did not strip `/sidecars/servicestack` before forwarding to SideStack
- the request path does not match any legacy route in the startup cache

### Requests return transformed error envelopes

This is expected when the downstream API returns an error and the legacy contract expects `ResponseStatus` on the facade response DTO.

## Current implementation notes

- Fixture-driven tests cover Swagger 1.2, ServiceStack OpenAPI 2.0, and target OpenAPI 3.0 shapes.
- The compatibility baseline currently covers exact matches, obvious near-matches, hard incompatibilities, and minimal explicit overrides for edge cases.
- SideStack is intentionally the compatibility boundary; the downstream Web API stays clean and ServiceStack-free.
