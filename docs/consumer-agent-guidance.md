# Give your agents the CodingRules guidance

The package contains `agent-guidance/agent-coding-rules.md`, with the judgments that analyzers can't
make. Agents don't find it on their own, so export it into your repository:

```sh
dotnet restore src/App/App.csproj
dotnet msbuild src/App/App.csproj -t:ExportCodingRulesAgentGuidance \
  -p:CodingRulesAgentGuidanceDirectory="$PWD/.codingrules"
```

Run it for one project, not for a solution. A relative directory starts at the project.

Then add this to the instructions your agent loads, such as `AGENTS.md`:

```markdown
Read and follow `.codingrules/agent-coding-rules.md` before changing C# code,
reviewing duplication or messages, or configuring builders.
```

Commit the exported file. Export it again when you update the package; this replaces the file, so
keep your own rules elsewhere. Nothing else in the repository changes, and a normal build doesn't
export.

`samples/AgentGuidance` in the CodingRules repository is a complete example.
