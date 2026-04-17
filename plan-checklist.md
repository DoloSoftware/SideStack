# SideStack Implementation Checklist

This checklist is the resumable execution plan for `SideStack`.

It is organized into phases with explicit dependencies so work can pause and resume cleanly. Each phase includes:

- scope
- dependency requirements
- completion criteria
- parallel work lanes when safe

## Status legend

- `[x]` complete
- `[ ]` not started
- `[-]` in progress

## Dependency rules

- Do not start a phase until its listed dependencies are complete.
- When a phase includes parallel lanes, those lanes may be worked simultaneously by separate agents if they do not change the same files or abstractions in conflicting ways.
- Prefer parallel work only after the dependency phase has produced stable contracts, interfaces, or fixtures.

---

## Phase 0 - Solution scaffold and repository baseline

Status: `[x]`

Depends on: none

Goal: establish the .NET solution, source layout, and test project structure.

Checklist:

- [x] Create `SideStack.sln`
- [x] Create `src\SideStack\SideStack.csproj`
- [x] Create `tests\SideStack.Tests\SideStack.Tests.csproj`
- [x] Add solution/project references
- [x] Verify `dotnet build`
- [x] Verify `dotnet test`

Completion criteria:

- Solution scaffolds successfully and validates cleanly.

---

## Phase 1 - Product definition and roadmap baseline

Status: `[x]`

Depends on: `Phase 0`

Goal: lock the product direction so implementation can proceed without major scope ambiguity.

Checklist:

- [x] Define the product goal and compatibility boundary
- [x] Define the routing and deployment assumptions
- [x] Define the ServiceStack version range and supported spec shapes
- [x] Define the v1 compatibility rules
- [x] Create `features.md`
- [x] Break features into epics
- [x] Create the high-level implementation roadmap

Completion criteria:

- The product definition is stable enough to begin engineering execution.

---

## Phase 2 - Fixture corpus and compatibility baseline

Status: `[x]`

Depends on: `Phase 1`

Goal: build the real compatibility corpus that anchors the entire implementation.

Checklist:

- [x] Create a fixture inventory for supported ServiceStack `4.0.62` to `4.5.14` examples
- [x] Collect representative Swagger `1.2` documents
- [x] Collect representative OpenAPI `2.0` documents from later ServiceStack versions
- [x] Collect corresponding target Web API OpenAPI documents
- [x] Cover multiple `[Route]` attributes per DTO
- [x] Cover verb-specific routes
- [x] Cover routes with no explicit verb
- [x] Cover path, query, body, form, and header parameter placement
- [x] Cover requiredness and enum / allowable-value metadata
- [x] Cover schema inclusion and exclusion rules
- [x] Cover type-shape differences across spec versions
- [x] Cover naming differences such as camelCase and lowercase_underscore
- [x] Cover `[ApiResponse]` response code and description metadata
- [x] Define golden expectations for normalization output
- [x] Define golden expectations for compatibility matching outcomes

Completion criteria:

- The repo contains a representative fixture set plus expected outcomes that define the intended v1 compatibility surface.

Parallel lanes after initial fixture inventory exists:

- Lane A: collect Swagger `1.2` fixtures
- Lane B: collect OpenAPI `2.0` fixtures
- Lane C: draft golden expectations and coverage matrix

---

## Phase 3 - Unified contract model and document ingestion

Status: `[x]`

Depends on: `Phase 2`

Goal: convert ServiceStack Swagger and target API documents into one internal contract model.

Checklist:

- [x] Define the internal normalized contract types
- [x] Model routes, verbs, parameters, payload schemas, and response metadata
- [x] Model schema/property naming variants without leaking spec-version quirks downstream
- [x] Implement ServiceStack Swagger `1.2` loader
- [x] Implement ServiceStack OpenAPI `2.0` loader
- [x] Implement target Web API OpenAPI loader
- [x] Resolve references and normalize parameter locations
- [x] Normalize type-shape differences such as `int` vs `integer` + `int32`
- [x] Normalize schema inclusion/exclusion metadata into the unified model
- [x] Verify loaders and normalization against golden fixtures

Completion criteria:

- All supported document shapes are parsed into one internal model and validated against fixture expectations.

Parallel lanes after internal model shapes are agreed:

- Lane A: implement ServiceStack Swagger `1.2` ingestion
- Lane B: implement ServiceStack OpenAPI `2.0` ingestion
- Lane C: implement target Web API OpenAPI ingestion

---

## Phase 4 - Startup compatibility engine and mapping cache

Status: `[x]`

Depends on: `Phase 3`

Goal: decide at startup whether SideStack can safely serve traffic and build the pod-lifetime mapping cache.

Checklist:

- [x] Design operation matching rules for route, verb, parameter, request, and response compatibility
- [x] Implement exact-match detection
- [x] Implement obvious near-match detection
- [x] Implement hard incompatibility detection
- [x] Encode the rule that obvious, semantics-preserving differences pass automatically
- [x] Classify mismatches into startup-failing versus warning-only outcomes
- [x] Build the in-memory mapping cache at startup
- [x] Expose compatibility summary data for traces, logs, and readiness
- [x] Block readiness when safe mappings cannot be built
- [x] Verify matcher outcomes against fixture golden data

Completion criteria:

- SideStack can load two contracts at startup, build a deterministic cache, and refuse readiness on hard incompatibilities.

Parallel lanes after matching rules are stable:

- Lane A: implement matcher and mismatch classifier
- Lane B: implement cache builder and startup orchestration
- Lane C: implement readiness integration and startup diagnostics

---

## Phase 5 - Runtime forwarding spine

Status: `[x]`

Depends on: `Phase 4`

Goal: build the thin runtime proxy path that uses the startup cache to forward compatible traffic.

Checklist:

- [x] Match inbound root-relative requests to cached operations
- [x] Implement downstream target resolution from configured ingress/base URL
- [x] Implement downstream target resolution from Kubernetes service address
- [x] Build the forwarding client abstraction
- [x] Forward HTTP method, path, query string, and selected headers
- [x] Forward request bodies with minimal mutation when no mapping changes are needed
- [x] Apply timeout and transport settings
- [x] Relay success responses before advanced transformation logic is layered in
- [x] Add integration tests for end-to-end forwarding

Completion criteria:

- Compatible requests can flow through SideStack to the downstream API using the startup mapping cache.

Parallel lanes after the forwarding abstraction is defined:

- Lane A: inbound routing and cache lookup
- Lane B: downstream target resolution and HTTP client path
- Lane C: integration test harness for forwarding flows

---

## Phase 6 - Request transformation pipeline

Status: `[x]`

Depends on: `Phase 5`

Goal: make request passthrough safe for near-matches by applying only the required compatibility transformations.

Checklist:

- [x] Transform route values when names or positions differ but mapping is obvious
- [x] Transform query parameters when naming or optionality differs safely
- [x] Transform header names and selection rules
- [x] Transform body payload property names when obvious and semantics-preserving
- [x] Handle content-type normalization where compatible
- [ ] Support minimal explicit request-side overrides for edge cases
- [x] Keep ServiceStack-specific request semantics inside the sidecar, not the downstream API
- [x] Add focused tests for request transformation behavior

Completion criteria:

- Request transformation handles all supported obvious differences plus narrowly configured edge cases.

---

## Phase 7 - Response and error shaping pipeline

Status: `[x]`

Depends on: `Phase 5`

Goal: return client-visible responses in the expected ServiceStack-compatible shape while keeping the downstream API modern.

Checklist:

- [x] Transform successful downstream response payloads when property names or shapes differ obviously
- [x] Preserve or map status codes appropriately
- [x] Restore expected client-visible response DTO shape at the facade boundary
- [x] Translate downstream failures into the expected legacy response DTO
- [x] Populate `ResponseStatus` based on the expected response DTO contract
- [x] Respect Swagger-described response metadata as the source of truth
- [x] Add focused tests for success and failure response shaping

Completion criteria:

- Clients receive expected success and error shapes for the supported compatibility surface.

Parallel note:

- `Phase 6` and `Phase 7` can proceed in parallel once `Phase 5` is stable, as long as request and response transformation abstractions are agreed first.

---

## Phase 8 - Configuration, observability, and deployment hardening

Status: `[x]`

Depends on: `Phase 5`

Goal: make the sidecar operable in Docker and Kubernetes with predictable startup and diagnosable behavior.

Checklist:

- [x] Define configuration for ServiceStack document source
- [x] Define configuration for target Web API document source
- [x] Define configuration for downstream ingress/base URL target
- [x] Define configuration for downstream Kubernetes service target
- [x] Define timeout and transport settings
- [x] Define minimal explicit override configuration
- [x] Add health endpoint
- [x] Add readiness endpoint tied to startup compatibility success
- [x] Add distributed traces for startup loading, analysis, forwarding, and failures
- [x] Add correlation propagation
- [x] Add focused structured logs for startup summaries and unexpected failures
- [x] Add metrics for request count, latency, failure count, and mapping exceptions
- [x] Add Docker-friendly runtime configuration defaults
- [x] Add Kubernetes / Helm-oriented configuration examples

Completion criteria:

- SideStack can be deployed and operated as a sidecar with reliable readiness and useful diagnostics.

Parallel note:

- `Phase 8` can run in parallel with `Phase 6` and `Phase 7` once `Phase 5` is stable.

---

## Phase 9 - End-to-end hardening, samples, and release readiness

Status: `[x]`

Depends on: `Phase 6`, `Phase 7`, `Phase 8`

Goal: close the final gaps so the project is maintainable, demonstrable, and safe to evolve.

Checklist:

- [x] Expand fixture coverage for missed edge cases
- [x] Add regression tests for previously discovered bugs
- [x] Add negative tests for startup blocking and incompatibility paths
- [x] Add full end-to-end tests covering ingress-stripped root-relative routing
- [x] Add sample local configuration
- [x] Add sample Kubernetes / Helm configuration
- [x] Add developer instructions for running SideStack locally
- [x] Add troubleshooting guidance for compatibility failures
- [x] Review roadmap and mark any remaining gaps

Completion criteria:

- The sidecar is tested, documented, and ready for ongoing implementation or deployment work without hidden planning gaps.

---

## Critical dependency graph

- `Phase 0 -> Phase 1 -> Phase 2 -> Phase 3 -> Phase 4 -> Phase 5`
- `Phase 6` depends on `Phase 5`
- `Phase 7` depends on `Phase 5`
- `Phase 8` depends on `Phase 5`
- `Phase 9` depends on `Phase 6`, `Phase 7`, and `Phase 8`

## Best next starting point

Start here when work resumes:

1. The current checklist is complete for the agreed v1 scope.
2. Any next work should be a new scoped feature or a new compatibility edge case, not unfinished baseline work.

At this point the core proxy pipeline, edge-case override model, documentation, fixtures, and hardening checklist are all in place for the agreed roadmap.
