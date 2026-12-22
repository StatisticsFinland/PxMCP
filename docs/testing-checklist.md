# PxMCP testing plan, checklist

A checked box means the indicated test or CI configuration
exists; it does **not** mean that a particular run passed, that every edge
case is covered, or that a deployment was verified. An unchecked box means
the capability was not found in this repository; it may exist elsewhere.

## T1a - Server and protocol tests

Run the repository tests from the root with `dotnet test`. These tests use
controlled or mocked upstream responses, not a live PX API.

- [x] Tool logic, parameter forwarding and representative errors
  ([tool tests](../PxMCP.Tests/Tools/)).
- [x] PX API client behavior with controlled HTTP responses, including
  timeouts and errors ([client tests](../PxMCP.Tests/Services/PxApiClientTests.cs)).
- [x] MCP tool discovery, descriptions and schemas
  ([discovery](../PxMCP.McpTests/ToolDiscoveryTests.cs),
  [schemas](../PxMCP.McpTests/ToolSchemaTests.cs)).
- [x] MCP parameter binding, results and error responses
  ([invocation tests](../PxMCP.McpTests/ToolInvocationTests.cs)).
- [x] HTTP startup, configuration, `/health` and `/mcp`
  ([HTTP application tests](../PxMCP.IntegrationTests/HttpApplicationTests.cs)).
- [x] Host/origin validation, request limits and cancellation
  ([validation tests](../PxMCP.IntegrationTests/McpRequestValidationTests.cs),
  [concurrency tests](../PxMCP.IntegrationTests/McpConcurrencyLimitTests.cs),
  [HTTP application tests](../PxMCP.IntegrationTests/HttpApplicationTests.cs)).
- [x] Representative framework logging tests for caller input
  ([framework logging](../PxMCP.IntegrationTests/FrameworkLoggingTests.cs),
  [binding logs](../PxMCP.IntegrationTests/HttpApplicationTests.cs)).
- [x] GitHub Actions configuration builds and runs tests on Linux and Windows
  ([CI workflow](../.github/workflows/ci.yml)). Check the relevant run
  separately to determine whether it passed.

## T1b - Deployment and data-path tests

These are checks against an MCP endpoint from outside the server process.
The repository's in-process and mocked tests do not establish that a
deployment or live data path works.

- [x] Configure an authorized endpoint and record the service version
  ([endpoint tests](../PxMCP.DeploymentTests/EndpointTests.cs),
  [deployment test workflow](../.github/workflows/deployment-tests.yml)).
  Check the relevant run separately to determine whether it passed.
- [x] Initialize MCP; check capabilities and `tools/list`
  ([protocol tests](../PxMCP.DeploymentTests/ProtocolTests.cs)).
- [x] Check database and table discovery, including pagination and invalid input
  ([discovery tests](../PxMCP.DeploymentTests/DiscoveryTests.cs)).
- [x] Check search: language, scope, pagination and empty results
  ([search tests](../PxMCP.DeploymentTests/SearchTests.cs)).
- [x] Check head metadata, dimension values and table metadata
  ([metadata tests](../PxMCP.DeploymentTests/MetadataTests.cs)).
- [x] Check query validation: valid filters, invalid selections and size limits
  ([validation tests](../PxMCP.DeploymentTests/ValidationTests.cs)).
- [x] Check data retrieval, missing values and error handling
  ([data tests](../PxMCP.DeploymentTests/DataTests.cs)).
- [x] Complete search -> metadata -> validation -> data retrieval
  ([chain tests](../PxMCP.DeploymentTests/ChainTests.cs)).
- [x] Compare selected results with an independent PX API response or versioned
  reference, matching observations by dimension-code coordinates
  ([comparison tests](../PxMCP.DeploymentTests/ComparisonTests.cs)).
  Check the relevant run separately to determine whether it passed.

## T2 - Controlled agent evaluation

- [ ] Define reviewed questions and independent references.
- [ ] Record model, harness, tool descriptions and test versions.
- [ ] Test an exact observation and a change between observations.
- [ ] Test whether an ambiguous question prompts clarification.
- [ ] Test missing data separately from a technical retrieval failure.
- [ ] Check values, selections, units, calculations, source and relevant notes.
- [ ] Record tool calls, visible answers, errors and latency; do not collect
  hidden reasoning.
- [ ] Report correctness, traceability and other outcomes separately.

## T3 - Third-party client compatibility

- [ ] Record client and model version, configuration, language and date.
- [ ] Connect to the authorized PxMCP endpoint.
- [ ] Verify tool discovery and a representative tool workflow.
- [ ] Record whether tools were actually used, the visible answer and citations.
- [ ] Check error presentation and client-specific limitations.
- [ ] Report results as observations for that client and configuration, not
  general certification.
