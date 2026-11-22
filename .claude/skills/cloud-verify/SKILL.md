---
name: cloud-verify
description: Use when building or testing in the Claude cloud workspace, which cannot reach nuget.org. Explains how to verify changes without NuGet access.
---

# Verifying without NuGet access (Claude cloud workspace only)

The Claude cloud workspace cannot reach nuget.org. Locally with Claude Code, just use `dotnet build && dotnet test`. In the cloud workspace:

- Build the package-free projects (`Contracts`, `Scenario`, `Agents.Core`, kernel, safety components) directly.
- Compile agent logic files plus the test files into a scratch console project together with a minimal xUnit shim (`Fact`, `Theory`, `InlineData`, `TestContext.Current.CancellationToken`, the `Assert` methods in use; mark `NotNull` with `[NotNull]`) and run all `[Fact]` methods via reflection.
- Exclude files that need packages or ASP.NET Core (NATS, YamlDotNet, Agent Framework, Blazor, `Bahamut.Web` and its tests in `FeedTests`). Those are verified by CI.
