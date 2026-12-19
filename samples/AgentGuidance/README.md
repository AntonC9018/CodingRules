# Sample consuming repository

`AgentGuidance.csproj` references the package, and `AGENTS.md` tells agents to read the exported
guidance. Export it with:

```sh
dotnet restore AgentGuidance.csproj
dotnet msbuild AgentGuidance.csproj -t:ExportCodingRulesAgentGuidance \
  -p:CodingRulesAgentGuidanceDirectory="$PWD/.codingrules"
```

`docs/consumer-agent-guidance.md` in the CodingRules source explains the steps.
