using DssHarness.Core;

namespace DssHarness.Tests;

public sealed class WorkTests
{
    /// <summary>
    /// A count of work with the most steps a test names holds as many steps as that, and the step past it throws in the counted
    /// flow, saying the most - every step before it taken, none after it; a count that names none holds any number, and a step
    /// outside every count never throws.
    /// </summary>
    [Fact]
    public void ACountWithAMostOfSteps_ThrowsAtTheStepPastIt_AndNotBefore()
    {
        var taken = 0;

        void Take(int steps)
        {
            for (var at = 0; at < steps; at++)
            {
                Work.Step();
                taken++;
            }
        }

        Assert.Equal(3, Work.Counted(() => Take(3), most: 3));

        taken = 0;
        var past = Assert.Throws<WorkPastMostException>(() => Work.Counted(() => Take(5), most: 3));

        Assert.Equal(("the work counted took a step past the most its count allows, 3", 3L, 3), (past.Message, past.Most, taken));
        Assert.Equal(5, Work.Counted(() => Take(5)));

        taken = 0;
        Take(5);
        Assert.Equal(5, taken);
    }

    /// <summary>
    /// A text made counts a step for each of its characters against the most its count names, as every other step does: a
    /// text that reaches the most is taken, one that takes the count past it throws in the counted flow, saying the most; a
    /// count that names none holds it whole.
    /// </summary>
    [Fact]
    public void ATextMade_CountsItsCharactersAgainstTheMostOfItsCount()
    {
        Assert.Equal(4, Work.Counted(() => Work.Text("abcd"), most: 4));

        var past = Assert.Throws<WorkPastMostException>(() => Work.Counted(() => Work.Text("abcde"), most: 4));

        Assert.Equal(("the work counted took a step past the most its count allows, 4", 4L), (past.Message, past.Most));
        Assert.Equal(5, Work.Counted(() => Work.Text("abcde")));
    }

    /// <summary>
    /// What a process makes once is no step of the count that first asks for it (Work.Once): made at the first ask and kept,
    /// the asks after given the same, and the count's own steps around it counted. Red where the first ask takes its steps, as a
    /// count at the first of several sizes then holds what those after it do not.
    /// </summary>
    [Fact]
    public void WhatAProcessMakesOnce_IsNoStepOfTheCountThatFirstAsksForIt()
    {
        var made = 0;
        var once = Work.Once(() =>
        {
            Work.Text("abcd");
            return ++made;
        });

        void Ask()
        {
            Work.Step();
            Assert.Equal(1, once.Value);
        }

        Assert.Equal((1L, 1L, 1), (Work.Counted(Ask), Work.Counted(Ask), made));
    }
}
