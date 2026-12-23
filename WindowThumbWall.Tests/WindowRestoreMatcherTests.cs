namespace WindowThumbWall.Tests;

public sealed class WindowRestoreMatcherTests
{
    private const string WpfSaved = "HwndWrapper[Example.exe;;11111111-1111-1111-1111-111111111111]";
    private const string WpfCurrent = "HwndWrapper[Example.exe;;22222222-2222-2222-2222-222222222222]";

    [Fact]
    public void FindBetterMatch_RequiresUniqueUnclaimedExactTitle()
    {
        SlotState saved = Saved("Chat | Former discussion | Example", Identity(11, 42, 123, appUserModelId: ""));
        WindowInfo provisional = Window(22, "Chat | Unrelated detailed project | Example", Identity(22, 84, 456, appUserModelId: ""));
        WindowInfo exact = Window(33, saved.Title, Identity(33, 99, 789, appUserModelId: ""));
        Assert.Same(exact, WindowRestoreMatcher.FindBetterMatch(saved, provisional.Handle, [provisional, exact], new HashSet<IntPtr>()));
        Assert.Null(WindowRestoreMatcher.FindBetterMatch(saved, provisional.Handle, [provisional, exact], new HashSet<IntPtr> { exact.Handle }));
        WindowInfo duplicate = Window(44, saved.Title, Identity(44, 99, 789, appUserModelId: ""));
        Assert.Null(WindowRestoreMatcher.FindBetterMatch(saved, provisional.Handle, [provisional, exact, duplicate], new HashSet<IntPtr>()));
        Assert.Null(WindowRestoreMatcher.FindBetterMatch(saved, provisional.Handle, [provisional], new HashSet<IntPtr>()));
    }

    [Fact]
    public void FindBetterMatch_DoesNotReplaceCurrentWindowWhenItsTitleMatchesAgain()
    {
        SlotState saved = Saved("Chat | Former discussion | Example", Identity(11, 42, 123, appUserModelId: ""));
        WindowInfo current = Window(22, saved.Title, Identity(22, 84, 456, appUserModelId: ""));
        Assert.Null(WindowRestoreMatcher.FindBetterMatch(saved, current.Handle, [current], new HashSet<IntPtr>()));
    }

    [Fact]
    public void FindBetterMatch_RechecksAmbiguityBeforeConfirmingLateCandidate()
    {
        SlotState saved = Saved("Chat | Former discussion | Example", Identity(11, 42, 123, appUserModelId: ""));
        WindowInfo provisional = Window(22, "Chat | Unrelated detailed project | Example", Identity(22, 84, 456, appUserModelId: ""));
        WindowInfo exact = Window(33, saved.Title, Identity(33, 99, 789, appUserModelId: ""));
        WindowInfo duplicate = Window(44, saved.Title, Identity(44, 99, 789, appUserModelId: ""));
        var tracker = new ProvisionalBinding(saved, new ThumbnailBinding(provisional.Handle, 1));

        Assert.Null(WindowRestoreMatcher.FindBetterMatch(saved, provisional.Handle, [provisional], new HashSet<IntPtr>()));
        Assert.Same(exact, WindowRestoreMatcher.FindBetterMatch(saved, provisional.Handle, [provisional, exact], new HashSet<IntPtr>()));
        Assert.False(tracker.Observe(new(new ThumbnailBinding(exact.Handle, 2))));
        Assert.Null(WindowRestoreMatcher.FindBetterMatch(saved, provisional.Handle, [provisional, exact, duplicate], new HashSet<IntPtr>()));
        tracker.Reset();
        Assert.False(tracker.Observe(new(new ThumbnailBinding(exact.Handle, 2))));
        Assert.True(tracker.Observe(new(new ThumbnailBinding(exact.Handle, 2))));
        Assert.Equal("Chat | Former discussion | Example", tracker.Anchor.Title);
    }

    [Fact]
    public void IsSavedLiveWindow_RequiresTheSameProcessInstanceAndStrongIdentity()
    {
        SlotState saved = Saved("Original title", Identity(11, 42, 123));
        WindowInfo current = Window(11, "Changed title", Identity(11, 42, 123));
        Assert.True(WindowRestoreMatcher.IsSavedLiveWindow(saved, current));
        WindowInfo reused = Window(11, "Changed title", Identity(11, 84, 456));
        Assert.False(WindowRestoreMatcher.IsSavedLiveWindow(saved, reused));
        WindowInfo missingId = Window(11, "Changed title", Identity(11, 42, 123, appUserModelId: ""));
        Assert.False(WindowRestoreMatcher.IsSavedLiveWindow(saved, missingId));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Match_RecoversExactTitleWhenWindowIdIsTemporarilyUnavailable(bool sameProcess)
    {
        SlotState saved = Saved("Remote session", Identity(11, 42, 123, appUserModelId: "example.session"));
        WindowInfo candidate = Window(sameProcess ? 11 : 22, "remote session",
            Identity(sameProcess ? 11 : 22, sameProcess ? 42u : 84u, sameProcess ? 123 : 456, appUserModelId: ""));

        Assert.Same(candidate, Assert.Single(WindowRestoreMatcher.Match([saved], [candidate])).Value);
        Assert.Equal("example.session", saved.Identity!.AppUserModelId);
    }

    [Fact]
    public void Match_RequiresExactTitleWhenSavedIdIsUnavailableOnCandidate()
    {
        SlotState saved = Saved("Remote session", Identity(11, 42, 123, appUserModelId: "example.session"));
        WindowInfo candidate = Window(22, "Remote sessions", Identity(22, 84, 456, appUserModelId: ""));
        Assert.Empty(WindowRestoreMatcher.Match([saved], [candidate]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Match_RecoversGeneratedWpfClassWithUniqueExactTitle(bool sameProcess)
    {
        SlotState saved = Saved("Example task list", Identity(11, 42, 123, appUserModelId: "", windowClassName: WpfSaved));
        WindowInfo candidate = Window(22, saved.Title, Identity(22, sameProcess ? 42u : 84u,
            sameProcess ? 123 : 456, appUserModelId: "", windowClassName: WpfCurrent));
        Assert.Same(candidate, Assert.Single(WindowRestoreMatcher.Match([saved], [candidate])).Value);
    }

    [Theory]
    [InlineData("HwndWrapper[Other.exe;;22222222-2222-2222-2222-222222222222]")]
    [InlineData("HwndWrapper[Example.exe;other;22222222-2222-2222-2222-222222222222]")]
    [InlineData("HwndWrapper[Example.exe;;not-a-guid]")]
    [InlineData("OtherClass")]
    public void Match_DoesNotRelaxUnrelatedOrMalformedClasses(string className)
    {
        SlotState saved = Saved("Example task list", Identity(11, 42, 123, windowClassName: WpfSaved));
        WindowInfo candidate = Window(22, saved.Title, Identity(22, 84, 456, windowClassName: className));
        Assert.Empty(WindowRestoreMatcher.Match([saved], [candidate]));
    }

    [Fact]
    public void Match_DoesNotUseFuzzyTitleWithChangedWpfClass()
    {
        SlotState saved = Saved("Example task list", Identity(11, 42, 123, windowClassName: WpfSaved));
        WindowInfo candidate = Window(22, "Example task lists", Identity(22, 84, 456, windowClassName: WpfCurrent));
        Assert.Empty(WindowRestoreMatcher.Match([saved], [candidate]));
    }

    [Fact]
    public void Match_RecoversUniqueWindowAfterTitleChanges()
    {
        SlotState saved = Saved("Chat | Project Alpha | Example", Identity(11, 42, 123, appUserModelId: ""));
        WindowInfo candidate = Window(22, "Chat | Project Beta | Example", Identity(22, 84, 456, appUserModelId: ""));
        Assert.Same(candidate, Assert.Single(WindowRestoreMatcher.Match([saved], [candidate])).Value);
    }

    [Fact]
    public void Match_PrefersUniqueExactTitleWhenGeneratedClassChanges()
    {
        SlotState saved = Saved("Task app", Identity(11, 42, 123, appUserModelId: "", windowClassName: WpfSaved));
        WindowInfo exact = Window(22, saved.Title, Identity(22, 84, 456, appUserModelId: "", windowClassName: WpfCurrent));
        WindowInfo other = Window(33, "Different task", Identity(33, 84, 456, appUserModelId: "", windowClassName: WpfCurrent));
        Assert.Same(exact, Assert.Single(WindowRestoreMatcher.Match([saved], [other, exact])).Value);
    }

    [Fact]
    public void Match_PrefersExactTitleForNewWindowInSameProcess()
    {
        SlotState saved = Saved("Task app", Identity(11, 42, 123, appUserModelId: "", windowClassName: WpfSaved));
        WindowInfo exact = Window(22, saved.Title, Identity(22, 42, 123, appUserModelId: "", windowClassName: WpfCurrent));
        WindowInfo other = Window(33, "Different task", Identity(33, 42, 123, appUserModelId: "", windowClassName: WpfCurrent));
        Assert.Same(exact, Assert.Single(WindowRestoreMatcher.Match([saved], [other, exact])).Value);
    }

    [Fact]
    public void Match_DoesNotRelaxMissingIdWhenAnotherWindowIsEligible()
    {
        SlotState saved = Saved("Task app", Identity(11, 42, 123, appUserModelId: "example.id"));
        WindowInfo exact = Window(22, saved.Title, Identity(22, 84, 456, appUserModelId: ""));
        WindowInfo other = Window(33, "Different task", Identity(33, 84, 456, appUserModelId: ""));
        Assert.Empty(WindowRestoreMatcher.Match([saved], [other, exact]));
    }

    [Fact]
    public void Match_LeavesDuplicateExactTitlesWithGeneratedClassUnresolved()
    {
        SlotState saved = Saved("Task app", Identity(11, 42, 123, appUserModelId: "", windowClassName: WpfSaved));
        WindowInfo first = Window(22, saved.Title, Identity(22, 84, 456, appUserModelId: "", windowClassName: WpfCurrent));
        WindowInfo second = Window(33, saved.Title, Identity(33, 84, 456, appUserModelId: "", windowClassName: WpfCurrent));
        var choices = new HashSet<int>();
        Assert.Empty(WindowRestoreMatcher.Match([saved], [first, second], choices));
        Assert.Contains(0, choices);
    }

    [Fact]
    public void Match_UsesUniqueSharedTitleStructureToDistinguishWindows()
    {
        SlotState saved = Saved("Chat | Former discussion | Example", Identity(11, 42, 123, appUserModelId: ""));
        WindowInfo intended = Window(22, "Chat | Unrelated detailed project | Example", Identity(22, 84, 456, appUserModelId: ""));
        WindowInfo other = Window(33, "Other activity | Example", Identity(33, 84, 456, appUserModelId: ""));
        Assert.Same(intended, Assert.Single(WindowRestoreMatcher.Match([saved], [other, intended])).Value);
    }

    [Fact]
    public void Match_DoesNotUseTitleStructureWhenMultipleCandidatesShareIt()
    {
        SlotState saved = Saved("Chat | Former discussion | Example", Identity(11, 42, 123, appUserModelId: ""));
        WindowInfo first = Window(22, "Chat | Unrelated detailed project | Example", Identity(22, 84, 456, appUserModelId: ""));
        WindowInfo second = Window(33, "Chat | Another detailed subject | Example", Identity(33, 84, 456, appUserModelId: ""));
        var choices = new HashSet<int>();
        Assert.Empty(WindowRestoreMatcher.Match([saved], [first, second], choices));
        Assert.Contains(0, choices);
    }

    [Fact]
    public void Match_DoesNotSelectUnrelatedSoleWindowForStructuredTitle()
    {
        SlotState saved = Saved("Chat | Former discussion | Example", Identity(11, 42, 123, appUserModelId: ""));
        WindowInfo other = Window(33, "Other activity | Example", Identity(33, 84, 456, appUserModelId: ""));
        var choices = new HashSet<int>();
        Assert.Empty(WindowRestoreMatcher.Match([saved], [other], choices));
        Assert.Contains(0, choices);
    }

    [Fact]
    public void Match_DoesNotUseSharedStructureToIgnoreMeaningfulNumbers()
    {
        SlotState saved = Saved("Chat | Project 2026 | Example", Identity(11, 42, 123, appUserModelId: ""));
        WindowInfo candidate = Window(22, "Chat | Project 2027 | Example", Identity(22, 84, 456, appUserModelId: ""));
        WindowInfo other = Window(33, "Other activity | Example", Identity(33, 84, 456, appUserModelId: ""));
        Assert.Empty(WindowRestoreMatcher.Match([saved], [candidate, other]));
    }

    [Fact]
    public void Match_DoesNotChooseStrongStructureOverCompetingWeakIdentity()
    {
        SlotState saved = Saved("Chat | Former discussion | Example",
            Identity(11, 42, 123, appUserModelId: "example.id", windowClassName: WpfSaved));
        WindowInfo first = Window(22, "Chat | Unrelated detailed project | Example",
            Identity(22, 84, 456, appUserModelId: "example.id", windowClassName: WpfSaved));
        WindowInfo second = Window(33, "Chat | Another detailed subject | Example",
            Identity(33, 84, 456, appUserModelId: "", windowClassName: WpfCurrent));
        var choices = new HashSet<int>();
        Assert.Empty(WindowRestoreMatcher.Match([saved], [first, second], choices));
        Assert.Contains(0, choices);
    }

    [Fact]
    public void Match_DoesNotPromoteStructuralRunnerUpWhenBestIsClaimed()
    {
        SlotState saved = Saved("Chat | Former discussion | Example", Identity(11, 42, 123, appUserModelId: ""));
        WindowInfo best = Window(22, "Chat | Unrelated detailed project | Example", Identity(22, 84, 456, appUserModelId: ""));
        WindowInfo other = Window(33, "Other activity | Example", Identity(33, 84, 456, appUserModelId: ""));
        var choices = new HashSet<int>();
        Assert.Empty(WindowRestoreMatcher.Match([saved], [best, other], choices, new HashSet<IntPtr> { best.Handle }));
        Assert.Contains(0, choices);
    }

    [Fact]
    public void Match_UsesUniqueSharedTitleStructureForGroupedCrops()
    {
        Guid group = Guid.NewGuid();
        SlotState first = Saved("Chat | Former discussion | Example", Identity(11, 42, 123, appUserModelId: ""));
        SlotState second = Saved(first.Title, Identity(11, 42, 123, appUserModelId: ""));
        first.CropSourceGroup = second.CropSourceGroup = group;
        WindowInfo intended = Window(22, "Chat | Unrelated detailed project | Example", Identity(22, 84, 456, appUserModelId: ""));
        WindowInfo other = Window(33, "Other activity | Example", Identity(33, 84, 456, appUserModelId: ""));
        var matches = WindowRestoreMatcher.Match([first, second], [other, intended]);
        Assert.Equal(2, matches.Count);
        Assert.All(matches.Values, match => Assert.Same(intended, match));
    }

    [Fact]
    public void Match_RecoversSingleWindowAfterPackageAndTitleChange()
    {
        const string oldFullName = "Contoso.Example_1.0.0.0_x64__123456789abcd";
        const string newFullName = "Contoso.Example_2.0.0.0_x64__123456789abcd";
        const string family = "Contoso.Example_123456789abcd";
        SlotState saved = Saved("Inbox - Account - Example", Identity(11, 42, 123, appUserModelId: "",
            windowClassName: "ExampleHost", executablePath: $@"C:\Program Files\WindowsApps\{oldFullName}\Example.exe"));
        WindowIdentity current = Identity(22, 84, 456, appUserModelId: "", windowClassName: "ExampleHost",
            executablePath: $@"C:\Program Files\WindowsApps\{newFullName}\Example.exe");
        current.PackageFullName = newFullName;
        current.PackageFamilyName = family;
        WindowInfo candidate = Window(22, "Mail - Account - Example", current);
        Assert.Same(candidate, Assert.Single(WindowRestoreMatcher.Match([saved], [candidate])).Value);
    }

    [Fact]
    public void Match_UsesTitleStructureAcrossPackageUpdate()
    {
        const string oldFullName = "Contoso.Example_1.0.0.0_x64__123456789abcd";
        const string newFullName = "Contoso.Example_2.0.0.0_x64__123456789abcd";
        const string family = "Contoso.Example_123456789abcd";
        string oldPath = $@"C:\Program Files\WindowsApps\{oldFullName}\Example.exe";
        string newPath = $@"C:\Program Files\WindowsApps\{newFullName}\Example.exe";
        SlotState saved = Saved("Chat | Former discussion | Example",
            Identity(11, 42, 123, appUserModelId: "", windowClassName: "ExampleHost", executablePath: oldPath));
        WindowIdentity firstIdentity = Identity(22, 84, 456, appUserModelId: "", windowClassName: "ExampleHost", executablePath: newPath);
        WindowIdentity secondIdentity = Identity(33, 84, 456, appUserModelId: "", windowClassName: "ExampleHost", executablePath: newPath);
        firstIdentity.PackageFullName = secondIdentity.PackageFullName = newFullName;
        firstIdentity.PackageFamilyName = secondIdentity.PackageFamilyName = family;
        WindowInfo first = Window(22, "Chat | Unrelated detailed project | Example", firstIdentity);
        WindowInfo second = Window(33, "Other activity | Example", secondIdentity);
        Assert.Same(first, Assert.Single(WindowRestoreMatcher.Match([saved], [first, second])).Value);
        Assert.Same(first, Assert.Single(WindowRestoreMatcher.Match([saved], [first])).Value);
    }

    [Fact]
    public void Match_RetriesUniqueReplacementWithoutOverwritingRuleAnchor()
    {
        var rules = new WindowSlotRules();
        SlotState intent = Saved("Remote session", Identity(11, 42, 123, appUserModelId: "example.session"));
        rules.SetRule(intent);
        SlotState waiting = rules.GetMatchState(intent);
        WindowInfo candidate = Window(22, waiting.Title, Identity(22, 42, 123, appUserModelId: ""));

        Assert.Empty(WindowRestoreMatcher.Match([waiting], []));
        Assert.Same(candidate, Assert.Single(WindowRestoreMatcher.Match([waiting], [candidate])).Value);
        Assert.Equal("example.session", Assert.Single(rules.All).Identity!.AppUserModelId);
        Assert.Equal("Remote session", Assert.Single(rules.All).TitleAnchor);
    }

    [Fact]
    public void Match_DoesNotUseTitleIndependentFallbackForMissingSavedId()
    {
        SlotState saved = Saved("Chat | Project Alpha | Example", Identity(11, 42, 123, appUserModelId: "example.app"));
        WindowInfo candidate = Window(22, "Chat | Project Beta | Example", Identity(22, 84, 456, appUserModelId: ""));
        Assert.Empty(WindowRestoreMatcher.Match([saved], [candidate]));
    }

    [Fact]
    public void Match_RejectsConflictingIdEvenWhenTitleAndClassMatch()
    {
        SlotState saved = Saved("Remote session", Identity(11, 42, 123, appUserModelId: "example.first"));
        WindowInfo candidate = Window(11, saved.Title, Identity(11, 42, 123, appUserModelId: "example.second"));
        Assert.Empty(WindowRestoreMatcher.Match([saved], [candidate]));
    }

    [Fact]
    public void Match_RejectsConflictingLastBindingIdWhenAnchorIdIsUnavailable()
    {
        SlotState saved = Saved("Remote session", Identity(null, null, null, appUserModelId: ""),
            lastBindingIdentity: Identity(11, 42, 123, appUserModelId: "example.first"));
        WindowInfo candidate = Window(22, saved.Title, Identity(22, 42, 123, appUserModelId: "example.second"));
        Assert.Empty(WindowRestoreMatcher.Match([saved], [candidate]));
    }

    [Fact]
    public void Match_RequiresExactTitleWhenOnlyLastBindingHasAnId()
    {
        SlotState saved = Saved("Remote session", Identity(null, null, null, appUserModelId: ""),
            lastBindingIdentity: Identity(11, 42, 123, appUserModelId: "example.first"));
        WindowInfo candidate = Window(22, "Remote sessions", Identity(22, 84, 456, appUserModelId: ""));
        Assert.Empty(WindowRestoreMatcher.Match([saved], [candidate]));
    }

    [Fact]
    public void Match_UsesUniqueTitleStructureInSameProcess()
    {
        SlotState saved = Saved("Chat | Project Alpha | Example", Identity(11, 42, 123, appUserModelId: ""));
        WindowInfo candidate = Window(22, "Chat | Project Beta | Example", Identity(22, 42, 123, appUserModelId: ""));
        Assert.Same(candidate, Assert.Single(WindowRestoreMatcher.Match([saved], [candidate])).Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Match_WeakenedLiveHandleDoesNotBypassCandidateUniqueness(bool missingId)
    {
        string savedClass = missingId ? "ExampleClass" : WpfSaved;
        string currentClass = missingId ? "ExampleClass" : WpfCurrent;
        string savedId = missingId ? "example.app" : "";
        SlotState saved = Saved("Remote session", Identity(11, 42, 123, appUserModelId: savedId, windowClassName: savedClass));
        WindowInfo first = Window(11, saved.Title, Identity(11, 42, 123, appUserModelId: "", windowClassName: currentClass));
        WindowInfo second = Window(22, saved.Title, Identity(22, 42, 123, appUserModelId: "", windowClassName: currentClass));
        var choices = new HashSet<int>();
        Assert.Empty(WindowRestoreMatcher.Match([saved], [first, second], choices));
        Assert.Contains(0, choices);
    }

    [Fact]
    public void Match_DoesNotTreatDifferentInstallPathsAsTheSameApp()
    {
        SlotState saved = Saved("Remote session", Identity(11, 42, 123, executablePath: @"C:\Apps\Example-v1\example.exe"));
        WindowInfo candidate = Window(22, saved.Title, Identity(22, 84, 456, executablePath: @"C:\Apps\Example-v2\example.exe"));
        Assert.Empty(WindowRestoreMatcher.Match([saved], [candidate]));
    }

    [Fact]
    public void Match_DoesNotUseTitleIndependentFallbackForClaimedWindow()
    {
        SlotState saved = Saved("Chat | Project Alpha | Example", Identity(11, 42, 123, appUserModelId: ""));
        WindowInfo candidate = Window(22, "Chat | Project Beta | Example", Identity(22, 84, 456, appUserModelId: ""));
        var choices = new HashSet<int>();
        Assert.Empty(WindowRestoreMatcher.Match([saved], [candidate], choices, new HashSet<IntPtr> { candidate.Handle }));
        Assert.Contains(0, choices);
    }

    [Fact]
    public void Match_DoesNotRecoverChangedTitleWhenMoreThanOneCandidateIsPlausible()
    {
        SlotState saved = Saved("Chat | Project Alpha | Example", Identity(11, 42, 123, appUserModelId: ""));
        WindowInfo first = Window(22, "Chat | Project Beta | Example", Identity(22, 84, 456, appUserModelId: ""));
        WindowInfo second = Window(33, "Chat | Project Gamma | Example", Identity(33, 84, 456, appUserModelId: ""));
        var choices = new HashSet<int>();
        Assert.Empty(WindowRestoreMatcher.Match([saved], [first, second], choices));
        Assert.Contains(0, choices);
    }

    [Fact]
    public void Match_DoesNotUseWeakenedEvidenceWhenCandidatesCompeteOrAreClaimed()
    {
        SlotState saved = Saved("Remote session", Identity(11, 42, 123, appUserModelId: "example.session"));
        WindowInfo first = Window(22, saved.Title, Identity(22, 84, 456, appUserModelId: ""));
        WindowInfo second = Window(33, saved.Title, Identity(33, 84, 456, appUserModelId: ""));
        var choices = new HashSet<int>();
        Assert.Empty(WindowRestoreMatcher.Match([saved], [first, second], choices));
        Assert.Contains(0, choices);
        choices.Clear();
        Assert.Empty(WindowRestoreMatcher.Match([saved], [first], choices, new HashSet<IntPtr> { first.Handle }));
        Assert.Contains(0, choices);
        choices.Clear();
        Assert.Empty(WindowRestoreMatcher.Match([saved, saved], [first], choices));
        Assert.Equal([0, 1], choices.Order());
    }

    [Fact]
    public void Match_RecoversSharedCropGroupWithoutMergingDistinctRules()
    {
        Guid group = Guid.NewGuid();
        SlotState first = Saved("Remote session", Identity(11, 42, 123, appUserModelId: "example.session"));
        SlotState second = Saved("Remote session", Identity(11, 42, 123, appUserModelId: "example.session"));
        first.CropSourceGroup = second.CropSourceGroup = group;
        WindowInfo candidate = Window(22, first.Title, Identity(22, 84, 456, appUserModelId: ""));
        var matches = WindowRestoreMatcher.Match([first, second], [candidate]);
        Assert.Equal(2, matches.Count);
        Assert.All(matches.Values, match => Assert.Same(candidate, match));
    }

    [Fact]
    public void Match_RequiresExplicitSourceChoiceForMigratedAmbiguousCropGroup()
    {
        Guid group = Guid.NewGuid();
        SlotState[] tiles =
        [
            new() { CropSourceGroup = group, RequireSourceChoice = true, ProcessName = "chrome",
                Title = "Dashboard", Identity = Identity(11, 42, 123) },
            new() { CropSourceGroup = group, RequireSourceChoice = true, ProcessName = "chrome",
                Title = "Dashboard", Identity = Identity(11, 42, 123) }
        ];
        var choices = new HashSet<int>();

        Assert.Empty(WindowRestoreMatcher.Match(tiles, [Window(22, "Dashboard", Identity(22, 84, 456))], choices));
        Assert.Equal([0, 1], choices.Order());
    }

    [Fact]
    public void Match_ReturnsBothTilesForAnExplicitSharedSource()
    {
        Guid group = Guid.NewGuid();
        SlotState[] tiles =
        [
            new() { CropSourceGroup = group, ProcessName = "chrome", Title = "Dashboard",
                Identity = Identity(11, 42, 123) },
            new() { CropSourceGroup = group, ProcessName = "chrome", Title = "Dashboard",
                Identity = Identity(11, 42, 123) }
        ];
        WindowInfo reopened = Window(22, "Dashboard", Identity(22, 84, 456));
        var choices = new HashSet<int>();

        Assert.Empty(WindowRestoreMatcher.Match(tiles, [], choices));
        var matches = WindowRestoreMatcher.Match(tiles, [reopened], choices);
        Assert.Equal(2, matches.Count);
        Assert.All(matches.Values, match => Assert.Same(reopened, match));
        Assert.Empty(choices);
    }

    [Fact]
    public void Match_SharedCropGroupDoesNotClaimReservedOrAmbiguousWindow()
    {
        Guid group = Guid.NewGuid();
        SlotState[] tiles =
        [
            new() { CropSourceGroup = group, ProcessName = "chrome", Title = "Dashboard",
                Identity = Identity(11, 42, 123) },
            new() { CropSourceGroup = group, ProcessName = "chrome", Title = "Dashboard",
                Identity = Identity(11, 42, 123) }
        ];
        WindowInfo reopened = Window(22, "Dashboard", Identity(22, 84, 456));
        var choices = new HashSet<int>();

        Assert.Empty(WindowRestoreMatcher.Match(tiles, [reopened], choices, new HashSet<IntPtr> { reopened.Handle }));
        Assert.Equal([0, 1], choices.Order());

        choices.Clear();
        WindowInfo competing = Window(33, "Dashboard", Identity(33, 99, 789));
        Assert.Empty(WindowRestoreMatcher.Match(tiles, [reopened, competing], choices));
        Assert.Equal([0, 1], choices.Order());
    }

    [Fact]
    public void LegacyAppMatch_AllowsNewProcessAfterBindingButRejectsSameProcessSibling()
    {
        var intent = new SlotState
        {
            ProcessName = "chrome",
            Title = "Project planning",
            LastBindingIdentity = Identity(11, 42, 123)
        };
        WindowInfo replacement = Window(22, intent.Title, Identity(22, 84, 456));
        WindowInfo sibling = Window(33, intent.Title, Identity(33, 42, 123));

        Assert.True(WindowSlotRules.IsLegacyAppMatch(intent, replacement));
        Assert.False(WindowSlotRules.HasConflictingLegacyLifetime(intent, replacement));
        Assert.True(WindowSlotRules.HasConflictingLegacyLifetime(intent, sibling));
    }

    [Fact]
    public void Match_UsesValidatedLiveHandleWhenUnreadCountChanges()
    {
        SlotState saved = Saved("(2) WhatsApp - Google Chrome", Identity(11, 42, 123));
        WindowInfo candidate = Window(11, "(3) WhatsApp - Google Chrome", Identity(11, 42, 123));
        WindowInfo sibling = Window(22, saved.Title, Identity(22, 42, 123));

        IReadOnlyDictionary<int, WindowInfo> matches = WindowRestoreMatcher.Match([saved], [sibling, candidate]);

        Assert.Same(candidate, Assert.Single(matches).Value);
    }

    [Fact]
    public void Match_LeavesSameProcessStructuredTitleTiesUnresolved()
    {
        SlotState saved = Saved("Chat | Former discussion | Example", Identity(11, 42, 123, appUserModelId: ""));
        WindowInfo first = Window(22, "Chat | Unrelated detailed project | Example", Identity(22, 42, 123, appUserModelId: ""));
        WindowInfo second = Window(33, "Chat | Another detailed subject | Example", Identity(33, 42, 123, appUserModelId: ""));
        var choices = new HashSet<int>();
        Assert.Empty(WindowRestoreMatcher.Match([saved], [first, second], choices));
        Assert.Contains(0, choices);
    }

    [Fact]
    public void Match_DoesNotTrustReusedStructuredHandleWithChangedTitle()
    {
        SlotState saved = Saved("Chat | Former discussion | Example", Identity(11, 42, 123, appUserModelId: ""));
        WindowInfo candidate = Window(11, "Chat | Unrelated detailed project | Example", Identity(11, 42, 123, appUserModelId: ""));
        Assert.Empty(WindowRestoreMatcher.Match([saved], [candidate]));
    }

    [Theory]
    [InlineData("New Tab - Google Chrome")]
    [InlineData("")]
    public void Match_DoesNotUseLoneSiblingWithWeakTitle(string title)
    {
        SlotState saved = Saved("WhatsApp - Google Chrome", Identity(11, 42, 123));
        WindowInfo candidate = Window(22, title, Identity(22, 84, 456));

        IReadOnlyDictionary<int, WindowInfo> matches = WindowRestoreMatcher.Match([saved], [candidate]);

        Assert.Empty(matches);
    }

    [Fact]
    public void Match_LeavesAmbiguousSameAppWindowsUnresolved()
    {
        SlotState saved = Saved("(2) WhatsApp - Google Chrome", Identity(11, 42, 123));
        WindowInfo[] candidates =
        [
            Window(22, saved.Title, Identity(22, 84, 456)),
            Window(33, "(3) WhatsApp - Google Chrome", Identity(33, 84, 456))
        ];

        IReadOnlyDictionary<int, WindowInfo> matches = WindowRestoreMatcher.Match([saved], candidates);

        Assert.Empty(matches);
    }

    [Fact]
    public void Match_UsesUniqueExactTitleForNewHandleInOriginalProcess()
    {
        SlotState saved = Saved("same title", Identity(11, 42, 123));
        WindowInfo sibling = Window(22, saved.Title, Identity(22, 42, 123));

        IReadOnlyDictionary<int, WindowInfo> matches = WindowRestoreMatcher.Match([saved], [sibling]);

        Assert.Same(sibling, Assert.Single(matches).Value);
    }

    [Fact]
    public void Match_AfterRebootIgnoresUnreadCountAndUsesNoPlacement()
    {
        SlotState saved = Saved("(2) WhatsApp - Google Chrome", Identity(11, 42, 123));
        WindowInfo[] candidates =
        [
            Window(22, "(37)  WHATSAPP - Google Chrome", Identity(22, 84, 456)),
            Window(33, "Team calendar - Google Chrome", Identity(33, 84, 456))
        ];

        IReadOnlyDictionary<int, WindowInfo> matches = WindowRestoreMatcher.Match([saved], candidates);

        Assert.Equal((IntPtr)22, Assert.Single(matches).Value.Handle);
    }

    [Fact]
    public void Match_DistinguishesWaitingFromAmbiguityOnLaterPasses()
    {
        SlotState saved = Saved("(2) WhatsApp - Google Chrome", Identity(11, 42, 123));
        WindowInfo first = Window(22, "(37) WhatsApp - Google Chrome", Identity(22, 84, 456));
        WindowInfo second = Window(33, "WhatsApp - Google Chrome", Identity(33, 84, 456));
        var needsChoice = new HashSet<int>();

        Assert.Empty(WindowRestoreMatcher.Match([saved], [], needsChoice));
        Assert.Empty(needsChoice);
        Assert.Empty(WindowRestoreMatcher.Match([saved], [first, second], needsChoice));
        Assert.Equal(0, Assert.Single(needsChoice));

        needsChoice.Clear();
        Assert.Same(first, Assert.Single(WindowRestoreMatcher.Match([saved], [first], needsChoice)).Value);
        Assert.Empty(needsChoice);
    }

    [Theory]
    [InlineData("Project planning dashboards", "News headlines", true)]
    [InlineData("Project planning dashboards", "Project planning dashboard", false)]
    public void Match_RequiresClearLeadForApproximateTitle(string bestTitle, string otherTitle, bool shouldRestore)
    {
        SlotState saved = Saved("Project planning dashboard", Identity(11, 42, 123));
        WindowInfo best = Window(22, bestTitle, Identity(22, 84, 456));
        WindowInfo other = Window(33, otherTitle, Identity(33, 84, 456));

        IReadOnlyDictionary<int, WindowInfo> matches = WindowRestoreMatcher.Match([saved], [other, best]);

        if (shouldRestore)
            Assert.Same(best, Assert.Single(matches).Value);
        else
            Assert.Empty(matches);
    }

    [Theory]
    [InlineData("Quarterly financial report Q4 2026", "Quarterly financial report Q4 2027")]
    [InlineData("New Tab - Google Chrome", "New Tab - Google Chrome")]
    public void Match_RejectsChangedMeaningfulNumbersAndExactGenericTitles(string savedTitle, string currentTitle)
    {
        SlotState saved = Saved(savedTitle, Identity(11, 42, 123));
        WindowInfo candidate = Window(22, currentTitle, Identity(22, 84, 456));

        Assert.Empty(WindowRestoreMatcher.Match([saved], [candidate]));
    }

    [Fact]
    public void Match_PrioritizesLiveMatchOverFuzzyClaimOnSameWindow()
    {
        SlotState fuzzy = Saved("Project planning dashboards", Identity(11, 42, 123));
        SlotState live = Saved("Project planning dashboard", Identity(22, 84, 456));
        WindowInfo candidate = Window(22, live.Title, Identity(22, 84, 456));

        var match = Assert.Single(WindowRestoreMatcher.Match([fuzzy, live], [candidate]));

        Assert.Equal(1, match.Key);
        Assert.Same(candidate, match.Value);
    }

    [Fact]
    public void Match_UsesWindowClassToDistinguishMainAndSecondaryWindows()
    {
        string outlookPath = @"C:\Program Files\Microsoft Office\root\Office16\OUTLOOK.EXE";
        SlotState saved = Saved(
            "Inbox - Outlook",
            Identity(null, null, null, appUserModelId: "outlook.app", windowClassName: "OutlookMainWindow", executablePath: outlookPath),
            "outlook");
        WindowInfo[] candidates =
        [
            Window(22, "Inbox - Outlook", Identity(22, 84, 456, appUserModelId: "outlook.app", windowClassName: "OutlookMainWindow", executablePath: outlookPath), "outlook"),
            Window(33, "Inbox - Outlook", Identity(33, 84, 456, appUserModelId: "outlook.app", windowClassName: "OutlookMessageWindow", executablePath: outlookPath), "outlook")
        ];

        IReadOnlyDictionary<int, WindowInfo> matches = WindowRestoreMatcher.Match([saved], candidates);

        Assert.Equal((IntPtr)22, Assert.Single(matches).Value.Handle);
    }

    [Fact]
    public void Match_DoesNotTrustAReusedHandleWhenProcessInstanceDiffers()
    {
        SlotState saved = Saved("WhatsApp", Identity(22, 84, 456));
        WindowInfo[] candidates =
        [
            Window(22, "New Tab", Identity(22, 99, 123)),
            Window(33, "Team calendar", Identity(33, 84, 456))
        ];

        IReadOnlyDictionary<int, WindowInfo> matches = WindowRestoreMatcher.Match([saved], candidates);

        Assert.Empty(matches);
    }

    [Fact]
    public void Match_DoesNotRestoreLegacyStateFromProcessAndTitleAlone()
    {
        SlotState saved = new() { ProcessName = "chrome", Title = "same title" };
        WindowInfo candidate = Window(22, "same title", Identity(22, 84, 456));

        IReadOnlyDictionary<int, WindowInfo> matches = WindowRestoreMatcher.Match([saved], [candidate]);

        Assert.Empty(matches);
    }

    [Fact]
    public void Match_LeavesSlotsUnresolvedWhenTheyCompeteForTheSameWindow()
    {
        SlotState[] savedSlots =
        [
            Saved("first", Identity(22, 84, 456)),
            Saved("second", Identity(22, 84, 456))
        ];
        WindowInfo candidate = Window(22, "changed", Identity(22, 84, 456));

        IReadOnlyDictionary<int, WindowInfo> matches = WindowRestoreMatcher.Match(savedSlots, [candidate]);

        Assert.Empty(matches);
    }

    [Fact]
    public void Match_RejectsAppUserModelIdMismatch()
    {
        SlotState saved = Saved("WhatsApp", Identity(null, null, null, appUserModelId: "saved.app"));
        WindowInfo candidate = Window(22, "WhatsApp", Identity(22, 84, 456, appUserModelId: "different.app"));

        IReadOnlyDictionary<int, WindowInfo> matches = WindowRestoreMatcher.Match([saved], [candidate]);

        Assert.Empty(matches);
    }

    [Fact]
    public void Match_UsesLastBindingIdentityWhenExactTitleStillMatches()
    {
        SlotState saved = Saved("Current title", Identity(null, null, null), lastBindingIdentity: Identity(11, 42, 123));
        WindowInfo candidate = Window(11, " current   title ", Identity(11, 42, 123));

        IReadOnlyDictionary<int, WindowInfo> matches = WindowRestoreMatcher.Match([saved], [candidate]);

        Assert.Same(candidate, Assert.Single(matches).Value);
    }

    [Fact]
    public void Match_DoesNotTrustReusedHandleForDifferentTitleInSameProcess()
    {
        SlotState saved = Saved("WhatsApp - Google Chrome", Identity(11, 42, 123));
        WindowInfo reused = Window(11, "Team calendar - Google Chrome", Identity(11, 42, 123));

        Assert.Empty(WindowRestoreMatcher.Match([saved], [reused]));
    }

    [Fact]
    public void Match_DoesNotTrustReusedLastBindingHandleForDifferentTitleInSameProcess()
    {
        SlotState saved = Saved(
            "WhatsApp - Google Chrome",
            Identity(null, null, null),
            lastBindingIdentity: Identity(11, 42, 123));
        WindowInfo reused = Window(11, "Team calendar - Google Chrome", Identity(11, 42, 123));

        Assert.Empty(WindowRestoreMatcher.Match([saved], [reused]));
    }

    [Fact]
    public void Match_DoesNotTrustExactHandleWithoutStrongAppIdentity()
    {
        SlotState saved = Saved("Project planning", new WindowIdentity
        {
            Handle = 11,
            ProcessId = 42,
            ProcessStartTimeUtcTicks = 123
        });
        WindowInfo candidate = Window(11, saved.Title, Identity(11, 42, 123));

        Assert.Empty(WindowRestoreMatcher.Match([saved], [candidate]));
    }

    [Fact]
    public void Match_DoesNotTrustExactHandleForGenericTitle()
    {
        SlotState saved = Saved("New Tab - Google Chrome", Identity(11, 42, 123));
        WindowInfo candidate = Window(11, "New Tab - Google Chrome", Identity(11, 42, 123));

        Assert.Empty(WindowRestoreMatcher.Match([saved], [candidate]));
    }

    [Fact]
    public void DetachedRuleMatchStateDropsPersistedHandleButKeepsProcessIdentity()
    {
        var rules = new WindowSlotRules();
        SlotState attached = Saved("WhatsApp - Google Chrome", Identity(11, 42, 123));
        rules.SetRule(attached);
        WindowRuleState rule = Assert.Single(rules.All);

        SlotState placeholder = WindowSlotRules.CreatePlaceholder(rule);
        SlotState matchState = rules.GetMatchState(placeholder);
        WindowInfo reused = Window(11, "Team calendar - Google Chrome", Identity(11, 42, 123));

        Assert.Null(placeholder.Identity?.Handle);
        Assert.Null(matchState.Identity?.Handle);
        Assert.Equal(42u, matchState.Identity?.ProcessId);
        Assert.Equal(123L, matchState.Identity?.ProcessStartTimeUtcTicks);
        Assert.Equal(@"C:\Program Files\Chrome\chrome.exe", matchState.Identity?.ExecutablePath);
        Assert.Equal("Chrome_WidgetWin_1", matchState.Identity?.WindowClassName);
        Assert.Equal("chrome.app", matchState.Identity?.AppUserModelId);
        Assert.Empty(WindowRestoreMatcher.Match([matchState], [reused]));
    }

    [Fact]
    public void Match_UsesLastBindingIdentityWithUniqueExactTitle()
    {
        SlotState saved = Saved("same title", Identity(11, 7, 70), lastBindingIdentity: Identity(11, 42, 123));
        WindowInfo sibling = Window(22, "same title", Identity(22, 42, 123));
        var needsChoice = new HashSet<int>();

        IReadOnlyDictionary<int, WindowInfo> matches = WindowRestoreMatcher.Match([saved], [sibling], needsChoice);

        Assert.Same(sibling, Assert.Single(matches).Value);
        Assert.Empty(needsChoice);
    }

    [Fact]
    public void Match_DoesNotSelectRunnerUpWhenBestTitleIsUnavailable()
    {
        SlotState saved = Saved("Project planning dashboard", Identity(11, 42, 123));
        WindowInfo best = Window(22, "Project planning dashboard", Identity(22, 84, 456));
        WindowInfo runnerUp = Window(33, "Project planning schedule", Identity(33, 84, 456));
        var needsChoice = new HashSet<int>();

        IReadOnlyDictionary<int, WindowInfo> matches = WindowRestoreMatcher.Match(
            [saved], [best, runnerUp], needsChoice, new HashSet<IntPtr> { best.Handle });

        Assert.Empty(matches);
        Assert.Equal(0, Assert.Single(needsChoice));
    }

    [Fact]
    public void Match_DoesNotFallBackFromUnavailableValidatedLiveHandle()
    {
        SlotState saved = Saved("WhatsApp - Google Chrome", Identity(11, 42, 123));
        WindowInfo live = Window(11, "(3) WhatsApp - Google Chrome", Identity(11, 42, 123));
        WindowInfo sibling = Window(22, "WhatsApp - Google Chrome", Identity(22, 84, 456));
        var needsChoice = new HashSet<int>();

        IReadOnlyDictionary<int, WindowInfo> matches = WindowRestoreMatcher.Match(
            [saved], [sibling, live], needsChoice, new HashSet<IntPtr> { live.Handle });

        Assert.Empty(matches);
        Assert.Equal(0, Assert.Single(needsChoice));
    }

    [Fact]
    public void Match_PreservesSignificantParenthesizedYear()
    {
        SlotState saved = Saved("(2026) Project planning dashboard", Identity(11, 42, 123));
        WindowInfo candidate = Window(22, "(2027) Project planning dashboard", Identity(22, 84, 456));

        Assert.Empty(WindowRestoreMatcher.Match([saved], [candidate]));
    }

    [Fact]
    public void Match_AllowsDistinctiveShortJapaneseExactTitleOnly()
    {
        SlotState saved = Saved("猫犬", Identity(11, 42, 123));
        WindowInfo exact = Window(22, "猫犬", Identity(22, 84, 456));
        WindowInfo approximate = Window(33, "猫狐", Identity(33, 84, 456));
        SlotState generic = Saved("無題", Identity(11, 42, 123));
        WindowInfo genericCandidate = Window(44, "無題", Identity(44, 84, 456));

        Assert.Same(exact, Assert.Single(WindowRestoreMatcher.Match([saved], [exact, approximate])).Value);
        Assert.Empty(WindowRestoreMatcher.Match([generic], [genericCandidate]));
        Assert.Empty(WindowRestoreMatcher.Match([saved], [approximate]));
    }

    [Theory]
    [InlineData("(2) WhatsApp - Google Chrome", "(37) WHATSAPP - Google Chrome", "chrome")]
    [InlineData("WhatsApp - Microsoft Edge", "(3) WhatsApp - Microsoft Edge", "msedge")]
    [InlineData("WhatsApp - Mozilla Firefox", "(19) WhatsApp - Mozilla Firefox", "firefox")]
    public void Match_NormalizesUnreadPrefixOnlyForWhatsApp(string savedTitle, string candidateTitle, string processName)
    {
        SlotState saved = Saved(savedTitle, Identity(11, 42, 123), processName);
        WindowInfo candidate = Window(22, candidateTitle, Identity(22, 84, 456), processName);

        Assert.Same(candidate, Assert.Single(WindowRestoreMatcher.Match([saved], [candidate])).Value);
    }

    private static SlotState Saved(
        string title,
        WindowIdentity identity,
        string processName = "chrome",
        WindowIdentity? lastBindingIdentity = null) => new()
    {
        ProcessName = processName,
        Title = title,
        Identity = identity,
        LastBindingIdentity = lastBindingIdentity
    };

    private static WindowInfo Window(long handle, string title, WindowIdentity identity, string processName = "chrome") => new()
    {
        Handle = (IntPtr)handle,
        ProcessName = processName,
        Title = title,
        Identity = identity
    };

    private static WindowIdentity Identity(
        long? handle,
        uint? processId,
        long? processStartTimeUtcTicks,
        string appUserModelId = "chrome.app",
        string windowClassName = "Chrome_WidgetWin_1",
        string executablePath = @"C:\Program Files\Chrome\chrome.exe") => new()
    {
        Handle = handle,
        ProcessId = processId,
        ProcessStartTimeUtcTicks = processStartTimeUtcTicks,
        ExecutablePath = executablePath,
        WindowClassName = windowClassName,
        AppUserModelId = appUserModelId
    };
}
