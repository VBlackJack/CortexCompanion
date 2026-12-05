// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Accessibility;
using CortexCompanion.Constants;

namespace CortexCompanion.Tests.Accessibility;

/// <summary>Guards the throttling of progress announcements to screen readers.</summary>
[TestClass]
public sealed class ProgressAnnouncementThrottleTests
{
    private const string Phase = "conversion";
    private const int Total = 1_000;

    [TestMethod]
    public void FirstObservationIsAnnounced()
    {
        ProgressAnnouncementThrottle throttle = new();

        Assert.IsTrue(throttle.ShouldAnnounce(Phase, 0, Total, completed: false));
    }

    [TestMethod]
    public void PollsInsideTheSameStepAreSilent()
    {
        ProgressAnnouncementThrottle throttle = new();
        throttle.ShouldAnnounce(Phase, 0, Total, completed: false);

        for (int current = 1; current < Total * AppConstants.ProgressAnnouncementStepPercent / 100; current += 7)
        {
            Assert.IsFalse(throttle.ShouldAnnounce(Phase, current, Total, completed: false), $"current={current}");
        }
    }

    [TestMethod]
    public void CrossingAStepIsAnnouncedOnce()
    {
        ProgressAnnouncementThrottle throttle = new();
        throttle.ShouldAnnounce(Phase, 0, Total, completed: false);
        int step = Total * AppConstants.ProgressAnnouncementStepPercent / 100;

        Assert.IsTrue(throttle.ShouldAnnounce(Phase, step, Total, completed: false));
        Assert.IsFalse(throttle.ShouldAnnounce(Phase, step + 1, Total, completed: false));
    }

    [TestMethod]
    public void PhaseChangeIsAnnouncedEvenWithoutANewStep()
    {
        ProgressAnnouncementThrottle throttle = new();
        throttle.ShouldAnnounce(Phase, 0, Total, completed: false);

        Assert.IsTrue(throttle.ShouldAnnounce("staging", 0, Total, completed: false));
        Assert.IsFalse(throttle.ShouldAnnounce("staging", 1, Total, completed: false));
    }

    [TestMethod]
    public void CompletionIsAnnouncedOnce()
    {
        ProgressAnnouncementThrottle throttle = new();
        throttle.ShouldAnnounce(Phase, Total - 1, Total, completed: false);
        throttle.ShouldAnnounce(Phase, Total, Total, completed: false);

        Assert.IsTrue(throttle.ShouldAnnounce(Phase, Total, Total, completed: true));
        Assert.IsFalse(throttle.ShouldAnnounce(Phase, Total, Total, completed: true));
    }

    [TestMethod]
    public void AnIndeterminateRunIsAnnouncedOncePerPhase()
    {
        ProgressAnnouncementThrottle throttle = new();

        Assert.IsTrue(throttle.ShouldAnnounce("indexation", 0, 0, completed: false));
        Assert.IsFalse(throttle.ShouldAnnounce("indexation", 0, 0, completed: false));
    }

    [TestMethod]
    public void ResetLetsTheNextRunAnnounceFromItsStart()
    {
        ProgressAnnouncementThrottle throttle = new();
        throttle.ShouldAnnounce(Phase, Total, Total, completed: true);

        throttle.Reset();

        Assert.IsTrue(throttle.ShouldAnnounce(Phase, 0, Total, completed: false));
    }

    [TestMethod]
    public void OutOfRangeCurrentIsClampedInsteadOfThrowing()
    {
        ProgressAnnouncementThrottle throttle = new();

        Assert.IsTrue(throttle.ShouldAnnounce(Phase, Total * 3, Total, completed: false));
        Assert.IsFalse(throttle.ShouldAnnounce(Phase, Total * 4, Total, completed: false));
    }
}
