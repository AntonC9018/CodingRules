using Xunit;

namespace CodingRules;

public sealed class PipelineSourceTests
{
    [Fact]
    public async Task PinnedWeightedTagBlocksAreAccepted()
    {
        const string source = """
            using System.Collections.Generic;
            using System.Collections.Immutable;
            using System.Linq;

            class C
            {
                sealed record Tag(string Name);
                sealed record RequiredTagGroup(Tag CanonicalTag, ImmutableArray<Tag> ConfiguredTags, float MaximumWeight);
                sealed record TagMatchOrigin(RequiredTagGroup Group, float Weight, bool isDirect);
                sealed record WeightedTagProjection(
                    Tag TargetTag,
                    float MaximumWeight,
                    float BaseWeight,
                    ImmutableArray<TagMatchOrigin> Origins);
                sealed record Builder(Tag Tag, List<Tag> ConfiguredTags, float MaximumWeight);

                static object M(List<Builder> groupOrder)
                {
                    var groups = groupOrder
                        .Select(x =>
                        {
                            var configuredTags = x.ConfiguredTags.ToImmutableArray();
                            return new RequiredTagGroup(x.Tag, configuredTags, x.MaximumWeight);
                        })
                        .ToImmutableArray();
                    var projections = groups
                        .Select(group =>
                        {
                            var origin = new TagMatchOrigin(group, group.MaximumWeight, isDirect: true);
                            ImmutableArray<TagMatchOrigin> origins = [origin];
                            return new WeightedTagProjection(
                                group.CanonicalTag,
                                group.MaximumWeight,
                                group.MaximumWeight,
                                origins);
                        })
                        .ToImmutableArray();
                    return projections;
                }
            }
            """;
        await Analyzers.For<PipelineAnalyzer>(Projects.Preview).WithSource(source).RunAsync();
    }

    [Fact]
    public async Task PinnedFormattableRendererBlockIsAccepted()
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Collections.Immutable;
            using System.Linq;

            class C
            {
                sealed record Skill(string Text);
                sealed record Language(string Name);
                sealed record Level(string Value);
                sealed record Info(Language Language, Level GeneralProficiencyLevel, ImmutableArray<Skill> Skills);

                static string Convert(string x) => x;
                static FormattableString Join(IEnumerable<FormattableString> xs, string separator) =>
                    $"{string.Join(separator, xs)}";

                static object M(ImmutableArray<Info> languages)
                {
                    var rows = languages.Select(static language =>
                    {
                        var languageName = Convert(language.Language.Name);
                        var proficiency = Convert(language.GeneralProficiencyLevel.Value);
                        var renderedSkills = language.Skills.Select(static skill =>
                        {
                            var renderedSkill = Convert(skill.Text);
                            return (FormattableString)$"{renderedSkill}";
                        });
                        var skills = Join(renderedSkills, ", ");
                        return (FormattableString)$"{languageName} & {proficiency} & {skills}";
                    });
                    return rows;
                }
            }
            """;
        await Analyzers.For<PipelineAnalyzer>(Projects.Preview).WithSource(source).RunAsync();
    }

    [Fact]
    public async Task PinnedRowInitializerAndSimpleTagConstructionRemainAllowed()
    {
        const string source = """
            using System.Collections.Generic;
            using System.Linq;

            class C
            {
                sealed record Field(string Value);
                sealed class Row
                {
                    public string[] Fields { get; init; } = null!;
                    public int LineNumber { get; init; }
                }
                sealed record Tag(string Name);

                static object M(List<List<Field>> rows)
                {
                    return rows
                        .Select((fields, index) => new Row
                        {
                            Fields = fields.Select(static field => field.Value).ToArray(),
                            LineNumber = index + 1,
                        })
                        .ToList();
                }

                static object Tags(Tag[] tags) => tags.Select(static tag => new Tag(tag.Name));
            }
            """;
        await Analyzers.For<PipelineAnalyzer>(Projects.Preview).WithSource(source).RunAsync();
    }

    [Theory]
    [InlineData("ToImmutableDictionary(x=>x.TargetTag)", "Database/ExperienceDatabase.cs", 1239)]
    [InlineData("ToDictionary(static tag=>tag.Name,StringComparer.OrdinalIgnoreCase)", "Database/Tag.cs", 1046)]
    [InlineData("ToImmutableDictionary(x=>x.TargetTag,x=>x.Value)", "Database/ExperienceDatabase.cs", 1388)]
    public async Task PinnedMaterializersUseTheirActualSelectorParameterNames(string expression, string file, int line)
    {
        var source = $$"""
            using System;
            using System.Collections.Immutable;
            using System.Linq;

            class C
            {
                sealed record Tag(string Name, string TargetTag, int Value);

                static object M(ImmutableArray<Tag> tags)
                {
            #line {{line}} "{{file}}"
                    return tags.{{expression}};
            #line default
                }
            }
            """;
        var original = await Fixes.Pipelines()
            .WithSource(source)
            .ExpectDiagnostic(PipelineAnalyzer.SelectorsRule)
            .RunAsync();
        Assert.Equal(file, Assert.Single(original.Diagnostics).Location.GetMappedLineSpan().Path);

        await Fixes.Pipelines()
            .WithSource(source)
            .Fix(PipelineAnalyzer.SelectorsRule).OnSingle()
            .ExpectCompiles()
            .ExpectNoDiagnostics()
            .RunAsync();
    }
}
