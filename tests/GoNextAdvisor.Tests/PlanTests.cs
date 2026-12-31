using GoNextAdvisor.Core.Advice;

namespace GoNextAdvisor.Tests;

public class PlanTests
{
    [Fact]
    public void Every_written_build_has_a_plan_a_pace_and_known_items_to_stack()
    {
        var knowledge = Knowledge.Load();
        Assert.All(knowledge.CharacterBuilds, build =>
        {
            Assert.NotNull(build.Plan);
            Assert.NotEqual("", build.Plan!.Map1);
            Assert.Equal(3, build.Goals!.Count);
            Assert.All(build.Stack!, item => Assert.Contains(item, knowledge.Items.Keys));
        });
    }
}
