# SideStack Feature List

## Goal

`SideStack` is a Docker-friendly ASP.NET Core sidecar that preserves the public HTTP contract of an existing ServiceStack API while forwarding traffic to a modern Web API implementation.

The sidecar should let clients keep calling the ServiceStack-shaped API contract while the underlying service evolves toward a fully ServiceStack-free Web API contract.

## Product assumptions

- The sidecar is an HTTP facade/proxy, not the system of record.
- The ServiceStack API contract is represented by an OpenAPI/Swagger document.
- The target Web API contract is also represented by an OpenAPI/Swagger document.
- SideStack is a runtime-only component for v1.
- Mappings are built during startup, validated before serving traffic, and cached for the lifetime of the pod.
- v1 should prefer inferred mappings and allow only minimal explicit overrides for edge cases.
- The underlying Web API project contains no ServiceStack references at all.
- The initial ServiceStack compatibility target is approximately ServiceStack `4.0.62` through `4.5.14`.
- The deployment ingress is expected to strip `/sidecars/servicestack` before forwarding traffic to the SideStack sidecar, so SideStack itself sees root-relative `/*` requests.
- SideStack should forward those root-relative requests to the downstream Web API using either:
  - a configured Web API ingress/base URL supplied through configuration, or
  - a direct Kubernetes service address.
- The target Web API will be intentionally designed to stay very close to the original ServiceStack contract:
  - same or equivalent paths
  - same or equivalent HTTP methods
  - same or equivalent POCO request/response shapes
- "Compatibility" means preserving client-visible behavior at the facade boundary while keeping ServiceStack-specific semantics out of the underlying Web API.
- If a response or error behavior is represented in the ServiceStack Swagger document, it must work through the sidecar.

## High-level required features

## 1. OpenAPI document ingestion

- Load a ServiceStack-derived Swagger document, including:
  - Swagger `1.2` output
  - OpenAPI `2.0` output from later ServiceStack versions
- Load a target Web API `swagger.json` / OpenAPI document.
- Support loading documents from:
  - local files
  - URLs
  - container-mounted configuration paths
- Validate that both documents are parseable and version-compatible enough for processing.

## 2. Contract normalization

- Normalize both API descriptions into a common internal contract model.
- Resolve schema references, operation IDs, parameters, request bodies, and response schemas.
- Strip or isolate ServiceStack-specific metadata so it never becomes a requirement of the underlying Web API implementation.
- Normalize the important ServiceStack cross-version metadata patterns reliably:
  - route and verb metadata, including multiple `[Route]` entries per DTO, verb-specific routes, and routes with no explicit verb
  - parameter location metadata such as path, query, body, form, and header
  - requiredness and enum / allowable-value constraints
  - schema inclusion rules driven by `[ApiMember]`, `[IgnoreDataMember]`, `ExcludeInSchema`, and services excluded from metadata
  - spec-version type-shape differences such as Swagger `int` versus OpenAPI `integer` + `int32`
  - naming-convention differences such as camelCase and lowercase_underscore property names
  - declared response codes and descriptions from `[ApiResponse]`
- Preserve the contract details needed for compatibility decisions:
  - route templates
  - HTTP methods
  - query/path/header/body parameters
  - status codes
  - payload models

## 3. Compatibility analysis

- Compare the ServiceStack contract to the target Web API contract.
- Detect exact matches, safe near-matches, and incompatibilities.
- Build an in-memory compatibility map at startup and reuse it for request processing.
- Allow obvious, semantics-preserving differences to pass automatically.
- Treat ServiceStack Swagger as the metadata source of truth for routes, verbs, parameter placement, and DTO schema.
- Produce a compatibility report covering:
  - missing endpoints
  - method mismatches
  - path mismatches
  - parameter mismatches
  - request body mismatches
  - response/status code mismatches
  - schema/property mismatches
- Distinguish hard failures from warnings so rollout can be controlled intentionally.

## 4. Request routing and forwarding

- Accept inbound requests using the ServiceStack-shaped contract.
- Match each inbound request to a mapped target Web API operation.
- Assume ingress has already stripped the external `/sidecars/servicestack` prefix before the request reaches SideStack.
- Treat inbound request paths as root-relative `/*` routes inside the sidecar.
- Forward the transformed request to the underlying Web API service.
- Support configurable downstream base addresses and timeouts.
- Allow the downstream target to be resolved from either:
  - a configured Web API ingress/base URL, or
  - a Kubernetes service address
- Preserve relevant transport details such as headers, query strings, and correlation identifiers.

## 5. Request transformation

- Map inbound ServiceStack-shaped request data into the target Web API request shape.
- Handle route, query, header, and body transformations.
- Normalize content types where compatibility rules allow it.
- Support deterministic field/property renaming where contracts are not perfectly identical.
- Support default values or enrichment rules only when explicitly configured.
- Ensure any ServiceStack-specific request semantics are handled in the sidecar rather than pushed into the Web API.

## 6. Response transformation

- Map target Web API responses back into the ServiceStack-compatible response shape expected by clients.
- Preserve status codes where possible.
- Support response body reshaping when property names or envelopes differ.
- Normalize error payloads into a consistent compatibility format when the target API no longer uses ServiceStack response semantics.
- Ensure any ServiceStack-specific response semantics are restored only at the facade boundary, not in the underlying Web API.
- Treat the ServiceStack Swagger document as the compatibility source of truth for response and error behavior.
- Translate target API failures into the expected legacy ServiceStack response shape by populating `ResponseStatus` on the expected response DTO.

## 7. Error and compatibility behavior

- Fail fast on invalid or incomplete startup configuration.
- Expose incompatible contract mappings clearly before serving traffic.
- Refuse readiness if startup mapping cannot be built safely.
- Provide configurable behavior for mismatches:
  - startup failure for hard incompatibilities
  - warnings for obvious, safe near-matches
  - optional per-operation overrides
- Surface transformation failures as explicit errors rather than silently dropping data.
- Treat casing, nullability, optional-property, and similar differences as acceptable when the intended mapping is obvious and semantics-preserving.
- Treat envelope-shape or payload-meaning changes as non-obvious unless clearly inferable.
- Do not promise preservation of ServiceStack behavior that is not represented in the supported Swagger output.

## 8. Configuration model

- Configure document sources, upstream base URL, routing behavior, and mapping rules through standard ASP.NET Core configuration.
- Support environment-variable friendly configuration for Docker deployment.
- Allow minimal explicit overrides for operations that cannot be inferred cleanly from the two Swagger documents.
- Separate global defaults from per-endpoint overrides.
- Support configuration for the downstream Web API target via Helm- or environment-provided settings.

## 9. Observability

- Distributed tracing for:
  - startup document loading
  - compatibility analysis
  - request forwarding
  - transformation failures
- Prefer traces over logs for normal request-path observability.
- Use focused structured logs for startup summary, incompatibility reporting, and unexpected failures.
- Correlation ID propagation.
- Health/readiness endpoints for container orchestration.
- Metrics for requests, failures, latency, and mapping exceptions.

## 10. Security and transport concerns

- Forward authentication/authorization context as configured.
- Control which headers are passed through, rewritten, or dropped.
- Support HTTPS upstream communication.
- Avoid logging sensitive payload data by default.

## 11. Docker and deployment readiness

- Run cleanly as a containerized sidecar.
- Use environment-based configuration suitable for orchestration platforms.
- Provide readiness behavior that fails when contracts cannot be loaded or mapped safely.
- Keep the startup-built compatibility cache alive for the lifetime of the running pod.
- Keep startup deterministic so broken compatibility does not go unnoticed in production.

## 12. Testability

- Unit tests for contract normalization and schema comparison.
- Unit tests for request/response mapping rules.
- Integration tests for forwarded request flows.
- Golden-file tests using representative ServiceStack and Web API OpenAPI documents.
- Negative tests for incompatibility and startup failure scenarios.

## 13. Developer experience

- Clear startup diagnostics describing what contract was loaded and what mismatches were found.
- A documented way to run SideStack locally against two OpenAPI documents.
- Sample configuration and sample compatibility scenarios.

## Likely non-goals for the first version

- Full semantic emulation of every ServiceStack runtime feature.
- Automatic correction of fundamentally incompatible target APIs.
- Bidirectional API contract generation.
- A rich mapping DSL or broad per-endpoint customization system.
- Adding ServiceStack dependencies or compatibility conventions into the underlying Web API codebase.
- UI-heavy management surfaces.

## Implementation epics

## Epic 1. Fixture corpus and compatibility baseline

Purpose: establish the real compatibility surface before core runtime logic is built.

Includes:

- Collect representative Swagger `1.2` and OpenAPI `2.0` fixtures from the supported ServiceStack `4.0.62` to `4.5.14` range.
- Curate fixture cases for:
  - multiple `[Route]` attributes per DTO
  - verb-specific and unspecified-verb routes
  - path/query/body/form/header parameters
  - requiredness and enum constraints
  - schema inclusion and exclusion rules
  - type-shape differences across spec versions
  - naming-convention differences
  - `[ApiResponse]`-declared response metadata
- Define the initial compatibility matrix and golden expectations for each fixture.

Definition of done:

- A fixture set exists that captures the intended v1 compatibility surface.
- Expected normalization and compatibility outcomes are documented in tests or fixture metadata.

## Epic 2. Contract ingestion and unified internal model

Purpose: load ServiceStack and Web API documents into one internal representation the rest of SideStack can rely on.

Includes:

- Load ServiceStack Swagger `1.2` documents.
- Load ServiceStack OpenAPI `2.0` documents.
- Load target Web API OpenAPI documents.
- Normalize routes, operations, parameters, payload schemas, and response metadata into a shared internal contract model.
- Normalize spec-version differences so downstream pipeline stages do not care whether the source was Swagger `1.2` or OpenAPI `2.0`.

Definition of done:

- Both supported ServiceStack document shapes and the target Web API document can be parsed into one internal model.
- Cross-version normalization is verified against fixture coverage.

## Epic 3. Compatibility analysis and startup mapping cache

Purpose: compare the legacy contract to the target contract and build the runtime mapping plan once at startup.

Includes:

- Compare normalized ServiceStack and Web API operations.
- Match routes, verbs, parameters, request bodies, response shapes, and status codes.
- Accept obvious, semantics-preserving differences automatically.
- Classify incompatibilities into startup-failing versus warning-only outcomes.
- Build and cache an in-memory compatibility map for pod lifetime use.
- Produce a startup compatibility summary suitable for traces, logs, and readiness decisions.

Definition of done:

- SideStack can build a deterministic startup mapping cache from the two documents.
- Incompatible mappings block readiness when configured as hard failures.

## Epic 4. Request routing and forwarding pipeline

Purpose: receive root-relative facade traffic and forward it to the downstream API using the startup-built mapping plan.

Includes:

- Match inbound requests to the cached operation map.
- Treat inbound requests as root-relative paths after ingress prefix stripping.
- Resolve the downstream target from configured ingress/base URL or Kubernetes service address.
- Forward HTTP method, route values, query string, selected headers, and body content.
- Apply transport settings such as timeouts and downstream base addressing.

Definition of done:

- A mapped request can be routed and forwarded to the downstream API with the correct target path and transport settings.

## Epic 5. Request transformation

Purpose: reshape client requests into the target Web API contract without pushing ServiceStack concerns into the downstream service.

Includes:

- Transform path, query, header, body, and form inputs.
- Apply obvious schema/name normalization rules.
- Support minimal explicit overrides for edge cases.
- Preserve intended client-visible semantics while keeping downstream payloads ServiceStack-free.

Definition of done:

- Request transformation works for the supported compatibility fixtures and override edge cases.

## Epic 6. Response and error shaping

Purpose: return ServiceStack-compatible responses to clients while translating modern downstream failures into legacy-compatible output.

Includes:

- Transform downstream success responses into the expected facade response DTO shape.
- Preserve or map status codes appropriately.
- Restore client-visible compatibility behavior at the facade boundary.
- Translate downstream failures by populating `ResponseStatus` on the expected response DTO.
- Respect Swagger-described response metadata as the compatibility contract.

Definition of done:

- Success and failure responses are returned in the expected client-visible shape across the supported fixture set.

## Epic 7. Configuration and deployment model

Purpose: make SideStack operable as a Docker/Kubernetes sidecar with predictable startup behavior.

Includes:

- Define configuration for:
  - ServiceStack Swagger source
  - target Web API Swagger source
  - downstream base URL or Kubernetes service target
  - timeouts
  - narrow override rules
- Support Helm- and environment-driven configuration.
- Enforce deterministic startup validation and readiness failure on invalid mappings.

Definition of done:

- SideStack can be configured for local and Kubernetes deployment without code changes.

## Epic 8. Observability and operational diagnostics

Purpose: make compatibility analysis and runtime forwarding observable without turning request flow into a log dump.

Includes:

- Emit distributed traces for startup loading, compatibility analysis, forwarding, and transformation failures.
- Propagate correlation identifiers.
- Emit focused structured logs for startup summaries, incompatibility reports, and unexpected failures.
- Provide health and readiness endpoints.
- Capture metrics for traffic, failure counts, latency, and mapping exceptions.

Definition of done:

- Operators can diagnose startup and runtime behavior primarily through traces, with concise logs and health signals.

## Epic 9. Testing, samples, and developer workflow

Purpose: make the product safe to evolve and understandable to work on.

Includes:

- Golden-file tests for ServiceStack fixtures and normalized contract output.
- Unit tests for comparison and transformation rules.
- Integration tests for end-to-end forwarding behavior.
- Negative tests for startup blocking and incompatibility handling.
- Sample local configuration and representative compatibility scenarios.

Definition of done:

- The expected v1 behavior is executable through tests and reproducible through local samples.

## Implementation roadmap

## Phase 0. Establish the compatibility corpus

Build the fixture set first. Without real Swagger examples from the supported ServiceStack range, later implementation decisions will be too speculative.

Primary output:

- representative ServiceStack fixtures
- golden expectations for normalization and compatibility

## Phase 1. Build the contract foundation

Implement document loaders and the unified internal contract model. This is the base layer every later capability depends on.

Primary output:

- ServiceStack Swagger `1.2` reader
- ServiceStack OpenAPI `2.0` reader
- target API document reader
- unified normalized contract model

## Phase 2. Build startup compatibility analysis

Implement comparison, startup validation, and the pod-lifetime mapping cache. This phase should make SideStack capable of deciding whether it can safely serve traffic.

Primary output:

- compatibility matcher
- mismatch classifier
- startup cache builder
- readiness gate

## Phase 3. Build the forwarding path

Implement request matching, downstream target resolution, forwarding, and basic response relay using the startup-built mapping cache.

Primary output:

- request routing pipeline
- downstream target resolver
- forwarding client abstraction

## Phase 4. Add transformation depth

Implement request/response mapping rules, obvious-difference handling, edge-case overrides, and `ResponseStatus`-based failure shaping.

Primary output:

- request transformer
- response transformer
- failure-shaping pipeline
- minimal override support

## Phase 5. Operationalize the sidecar

Add configuration, health/readiness, traces, metrics, and deployment-oriented behavior so the service is safe to run in Docker/Kubernetes.

Primary output:

- production configuration model
- health and readiness endpoints
- tracing and metrics
- startup diagnostics

## Phase 6. Harden with test depth and samples

Expand coverage with fixture-driven regression tests and examples that make the system maintainable and explainable.

Primary output:

- expanded fixture coverage
- integration and negative tests
- sample configs and usage docs

## Suggested first implementation slice

If you want the fastest path to meaningful progress, start with this narrow vertical slice:

1. Fixture corpus for a few representative Swagger `1.2` and OpenAPI `2.0` documents.
2. Unified internal contract model plus document loaders.
3. Startup compatibility matcher for routes, verbs, parameters, and response metadata.
4. Readiness failure when mappings cannot be built safely.

That slice gives you a real compatibility engine before you invest in the full forwarding and transformation runtime.
