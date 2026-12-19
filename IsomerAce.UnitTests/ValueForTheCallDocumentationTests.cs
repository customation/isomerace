namespace IsomerAce.UnitTests;

/// <summary>The example of docs/objects.md and docs/mapper.md for a value for the call, as it is written there.</summary>
public sealed class ValueForTheCallDocumentationTests
{
    public sealed record Lookups(IReadOnlyDictionary<string, string> Titles, IReadOnlyDictionary<string, int> Ranks);

    public sealed class Step
    {
        public string Id { get; set; } = "";
    }

    public sealed class StepModel
    {
        public string? Title { get; set; }
    }

    public sealed class Activity
    {
        public string Id { get; set; } = "";
    }

    public sealed record ActivityModel(string Id, int Rank);

    public sealed class Blueprint
    {
        public List<Step> Steps { get; set; } = [];

        public List<Activity> Activities { get; set; } = [];
    }

    public sealed class BlueprintModel
    {
        public List<StepModel> Steps { get; set; } = [];

        public List<ActivityModel> Activities { get; set; } = [];
    }

    [Fact]
    public void TheExampleGivesEachFunctionTheLookupsOfTheCall()
    {
        Mapper<Step, StepModel>.Configure(map => map
            .Set(model => model.Title, (Step step, Lookups lookups) => lookups.Titles[step.Id]));

        MapperConversions.Add<Activity, Lookups, ActivityModel>(
            (activity, lookups) => new ActivityModel(activity.Id, lookups.Ranks[activity.Id]));

        Lookups lookups = new(
            new Dictionary<string, string> { ["s1"] = "Draft" },
            new Dictionary<string, int> { ["a1"] = 3 });
        Blueprint blueprint = new() { Steps = [new Step { Id = "s1" }], Activities = [new Activity { Id = "a1" }] };

        BlueprintModel model = Mapper<Blueprint, BlueprintModel>.With(lookups).Map(blueprint);   // Steps and Activities get the same lookups

        Assert.Equal("Draft", model.Steps[0].Title);
        Assert.Equal(new ActivityModel("a1", 3), model.Activities[0]);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => Mapper<Step, StepModel>.Map(new Step { Id = "s1" }));
        Assert.Equal(
            "Mapper<Step, StepModel> sets StepModel.Title with a function that needs a Lookups, and this call has no value. Make the call with With(...).",
            error.Message);
    }
}
