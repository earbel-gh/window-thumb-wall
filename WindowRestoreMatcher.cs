using System.Text.RegularExpressions;

namespace WindowThumbWall;

internal static class WindowRestoreMatcher
{
    private const double MinimumTitleSimilarity = 0.85;
    private const double MinimumTitleLead = 0.10;
    private const int MaximumFuzzyTitleLength = 512;

    private static readonly Regex Whitespace = new(@"\s+");
    private static readonly Regex UnreadCountPrefix = new(@"^\(\p{Nd}+\)\s+");
    private static readonly Regex Numbers = new(@"\p{Nd}+");

    internal static IReadOnlyDictionary<int, WindowInfo> Match(
        IReadOnlyList<SlotState> savedSlots,
        IReadOnlyList<WindowInfo> windows,
        ISet<int>? needsChoice = null,
        IReadOnlySet<IntPtr>? unavailableHandles = null)
    {
        if (savedSlots.Any(slot => slot.RequireSourceChoice))
        {
            var eligible = savedSlots.Select((slot, index) => (slot, index))
                .Where(entry => !entry.slot.RequireSourceChoice).ToArray();
            foreach (var entry in savedSlots.Select((slot, index) => (slot, index))
                         .Where(entry => entry.slot.RequireSourceChoice))
                needsChoice?.Add(entry.index);
            var eligibleChoices = new HashSet<int>();
            var eligibleMatches = Match(eligible.Select(entry => entry.slot).ToArray(), windows,
                eligibleChoices, unavailableHandles);
            foreach (int index in eligibleChoices)
                needsChoice?.Add(eligible[index].index);
            return eligibleMatches.ToDictionary(pair => eligible[pair.Key].index, pair => pair.Value);
        }

        if (!savedSlots.Any(slot => slot.CropSourceGroup != null))
            return MatchDistinct(savedSlots, windows, needsChoice, unavailableHandles);

        var groups = savedSlots.Select((slot, index) => (slot, index))
            .GroupBy(entry => (entry.slot.CropSourceGroup, Index: entry.slot.CropSourceGroup == null ? entry.index : -1))
            .Select(group => group.ToArray()).ToArray();
        var representatives = groups.Select(group => group
            .OrderByDescending(entry => windows.Any(window => IsValidatedHandleMatch(entry.slot, window)))
            .ThenByDescending(entry => entry.slot.RuleId != null).First().slot).ToArray();
        var choices = new HashSet<int>();
        var matches = MatchDistinct(representatives, windows, choices, unavailableHandles);
        foreach (int groupIndex in choices)
            foreach (var entry in groups[groupIndex])
                needsChoice?.Add(entry.index);
        return matches.SelectMany(pair => groups[pair.Key].Select(entry => (entry.index, pair.Value)))
            .ToDictionary(entry => entry.index, entry => entry.Value);
    }

    private static IReadOnlyDictionary<int, WindowInfo> MatchDistinct(
        IReadOnlyList<SlotState> savedSlots, IReadOnlyList<WindowInfo> windows,
        ISet<int>? needsChoice, IReadOnlySet<IntPtr>? unavailableHandles)
    {
        var liveMatches = new Dictionary<int, WindowInfo>();
        var liveMatchHandles = new HashSet<IntPtr>();
        var unmatchedSlots = new List<int>();

        for (int slotIndex = 0; slotIndex < savedSlots.Count; slotIndex++)
        {
            SlotState saved = savedSlots[slotIndex];
            WindowInfo[] candidates = windows
                .Where(window => IsValidatedHandleMatch(saved, window))
                .ToArray();

            foreach (WindowInfo candidate in candidates)
                liveMatchHandles.Add(candidate.Handle);
            if (candidates.Length == 1)
            {
                MatchesAppEvidence(saved, candidates[0], out bool weakened);
                bool competingWindow = weakened &&
                    windows.Count(window => window.Handle != IntPtr.Zero &&
                        MatchesAppEvidence(saved, window, out _)) != 1;
                if (competingWindow || unavailableHandles?.Contains(candidates[0].Handle) == true)
                    needsChoice?.Add(slotIndex);
                else
                    liveMatches.Add(slotIndex, candidates[0]);
            }
            else if (candidates.Length == 0)
                unmatchedSlots.Add(slotIndex);
            else
                needsChoice?.Add(slotIndex);
        }

        var titleMatches = new Dictionary<int, WindowInfo>();
        foreach (int slotIndex in unmatchedSlots)
        {
            WindowInfo? match = FindBestTitleMatch(savedSlots[slotIndex], windows, out bool ambiguous);
            // Rank before excluding claimed windows; don't silently promote a runner-up.
            if (match != null &&
                !liveMatchHandles.Contains(match.Handle) &&
                unavailableHandles?.Contains(match.Handle) != true)
                titleMatches.Add(slotIndex, match);
            else if (ambiguous || match != null)
                needsChoice?.Add(slotIndex);
        }

        var result = new Dictionary<int, WindowInfo>();
        foreach (var group in liveMatches.Concat(titleMatches).GroupBy(pair => pair.Value.Handle))
        {
            if (group.Count() == 1)
            {
                var match = group.Single();
                result.Add(match.Key, match.Value);
            }
            else
            {
                foreach (var match in group)
                    needsChoice?.Add(match.Key);
            }
        }
        return result;
    }

    private static WindowInfo? FindBestTitleMatch(SlotState saved, IReadOnlyList<WindowInfo> windows, out bool ambiguous)
    {
        ambiguous = false;
        if (saved.Identity is not { } identity || !HasStrongEvidence(identity))
            return null;

        WindowIdentity lastBindingIdentity = saved.LastBindingIdentity ?? identity;

        string savedTitle = NormalizeTitle(saved.Title, saved.ProcessName);
        if (!IsMeaningfulTitle(savedTitle))
            return null;

        var eligible = windows
            .Where(window => window.Handle != IntPtr.Zero)
            .Select(window =>
            {
                bool compatible = MatchesAppEvidence(saved, window, out bool weakened);
                return (Window: window, Title: NormalizeTitle(window.Title, window.ProcessName),
                    WeakIdentity: weakened, Compatible: compatible);
            })
            .Where(candidate => candidate.Compatible)
            .ToArray();
        var matches = eligible
            .Where(candidate => IsMeaningfulTitle(candidate.Title))
            .Select(candidate => (candidate.Window, candidate.Title, candidate.WeakIdentity,
                Score: HasTitleStructure(savedTitle) && !HasMatchingTitleStructure(savedTitle, candidate.Title)
                    ? 0 : TitleSimilarity(savedTitle, candidate.Title)))
            .OrderByDescending(candidate => candidate.Score)
            .Take(2)
            .ToArray();

        if (matches.Length == 0)
            return null;

        if (matches[0].Score < MinimumTitleSimilarity)
        {
            var structuralMatches = eligible.Where(candidate =>
                HasMatchingTitleStructure(savedTitle, candidate.Title)).ToArray();
            if (structuralMatches.Length == 1 && !structuralMatches[0].WeakIdentity &&
                !IsReusedSavedHandle(lastBindingIdentity, structuralMatches[0].Window))
                return structuralMatches[0].Window;

            // A title-independent match is intentionally restricted to an otherwise
            // exact identity and a single candidate; this is still best-effort.
            if (eligible.Length != 1 || eligible[0].WeakIdentity ||
                HasTitleStructure(savedTitle) ||
                !IsFuzzyTitle(savedTitle) || !IsFuzzyTitle(eligible[0].Title) ||
                IsSameProcessInstance(lastBindingIdentity, eligible[0].Window.Identity!) ||
                !Numbers.Matches(savedTitle).Select(match => match.Value)
                    .SequenceEqual(Numbers.Matches(eligible[0].Title).Select(match => match.Value)))
            {
                ambiguous = eligible.Length > 1 || HasTitleStructure(savedTitle);
                return null;
            }
            return eligible[0].Window;
        }

        WindowInfo best = matches[0].Window;
        bool exactTitle = string.Equals(savedTitle, matches[0].Title, StringComparison.Ordinal);
        bool sameProcess = best.Identity is { } candidate && IsSameProcessInstance(lastBindingIdentity, candidate);
        bool uniqueStructure = !matches[0].WeakIdentity &&
            HasMatchingTitleStructure(savedTitle, matches[0].Title) &&
            !IsReusedSavedHandle(lastBindingIdentity, best) &&
            eligible.Count(candidate => HasMatchingTitleStructure(savedTitle, candidate.Title)) == 1;
        ambiguous = (matches.Length == 2 && matches[0].Score < matches[1].Score + MinimumTitleLead) ||
            (matches[0].WeakIdentity && !exactTitle) ||
            (HasMissingId(saved, best.Identity!) && (!exactTitle || eligible.Length != 1)) ||
            (sameProcess && !exactTitle && !uniqueStructure);
        return ambiguous ? null : best;
    }

    private static bool HasMatchingTitleStructure(string saved, string current)
    {
        string[] savedParts = saved.Split('|', StringSplitOptions.TrimEntries);
        string[] currentParts = current.Split('|', StringSplitOptions.TrimEntries);
        return HasTitleStructure(saved) && HasTitleStructure(current) &&
            string.Equals(savedParts[0], currentParts[0], StringComparison.Ordinal) &&
            string.Equals(savedParts[^1], currentParts[^1], StringComparison.Ordinal) &&
            Numbers.Matches(saved).Select(match => match.Value)
                .SequenceEqual(Numbers.Matches(current).Select(match => match.Value));
    }

    private static bool HasTitleStructure(string title)
    {
        string[] parts = title.Split('|', StringSplitOptions.TrimEntries);
        return parts.Length >= 3 && parts.All(part => part.Length > 0) &&
            IsFuzzyTitle(parts[0]) && IsFuzzyTitle(parts[^1]);
    }

    private static string NormalizeTitle(string? title, string? processName)
    {
        string normalized = Whitespace.Replace(title ?? string.Empty, " ").Trim().ToLowerInvariant();
        string? browserName = processName?.ToLowerInvariant() switch
        {
            "chrome" => "google chrome",
            "msedge" => "microsoft edge",
            "firefox" => "mozilla firefox",
            _ => null
        };

        if (browserName != null)
        {
            string suffix = " - " + browserName;
            if (normalized.EndsWith(suffix, StringComparison.Ordinal))
                normalized = normalized[..^suffix.Length].TrimEnd();
            Match unreadPrefix = UnreadCountPrefix.Match(normalized);
            if (unreadPrefix.Success &&
                string.Equals(normalized[unreadPrefix.Length..], "whatsapp", StringComparison.Ordinal))
            {
                normalized = normalized[unreadPrefix.Length..];
            }
        }

        return normalized;
    }

    internal static bool IsExactTitleMatch(SlotState saved, WindowInfo candidate)
    {
        string title = NormalizeTitle(saved.Title, saved.ProcessName);
        return IsMeaningfulTitle(title) &&
            string.Equals(title, NormalizeTitle(candidate.Title, candidate.ProcessName), StringComparison.Ordinal);
    }

    internal static bool IsSavedLiveWindow(SlotState saved, WindowInfo candidate)
    {
        WindowIdentity? previous = saved.LastBindingIdentity ?? saved.Identity;
        return previous?.Handle is long handle && handle != 0 &&
            handle == candidate.Handle.ToInt64() && candidate.Identity is { } current &&
            IsSameProcessInstance(previous, current) &&
            MatchesAppEvidence(saved, candidate, out bool weakened) && !weakened &&
            MatchesStoredStrongFields(previous, current);
    }

    internal static bool IsExactCompatibleMatch(SlotState saved, WindowInfo candidate) =>
        IsExactTitleMatch(saved, candidate) && MatchesAppEvidence(saved, candidate, out _);

    internal static WindowInfo? FindBetterMatch(
        SlotState saved, IntPtr currentHandle, IReadOnlyList<WindowInfo> windows,
        IReadOnlySet<IntPtr> unavailableHandles)
    {
        IReadOnlyDictionary<int, WindowInfo> matches = Match([saved], windows, unavailableHandles: unavailableHandles);
        if (!matches.TryGetValue(0, out WindowInfo? candidate) ||
            candidate.Handle == currentHandle ||
            !IsExactTitleMatch(saved, candidate))
            return null;

        return candidate;
    }

    private static bool IsMeaningfulTitle(string title) =>
        !IsGenericTitle(title) &&
        ((title.Length >= 4 && title.Any(char.IsLetter)) || CountJapaneseLetters(title) >= 2);

    private static bool IsFuzzyTitle(string title) =>
        !IsGenericTitle(title) && title.Length >= 4 && title.Any(char.IsLetter);

    private static bool IsGenericTitle(string title) =>
        title is "new tab" or "new window" or "about:blank" or "untitled" or
            "google chrome" or "microsoft edge" or "mozilla firefox" or "outlook" or "microsoft outlook" or
            "新しいタブ" or "新規タブ" or "無題" or "空白" or "空白ページ" or
            "ホーム" or "スタートページ" or "新しいウィンドウ" or "タイトルなし";

    private static int CountJapaneseLetters(string title) => title.Count(character =>
        (int)character is >= 0x3040 and <= 0x309F or
        >= 0x30A0 and <= 0x30FF or
        >= 0x31F0 and <= 0x31FF or
        >= 0x3400 and <= 0x4DBF or
        >= 0x4E00 and <= 0x9FFF or
        >= 0xF900 and <= 0xFAFF);

    private static double TitleSimilarity(string saved, string candidate)
    {
        if (saved == candidate)
            return IsMeaningfulTitle(saved) ? 1 : 0;

        if (!IsFuzzyTitle(saved) || !IsFuzzyTitle(candidate))
            return 0;

        int length = Math.Max(saved.Length, candidate.Length);
        if (length > MaximumFuzzyTitleLength ||
            !Numbers.Matches(saved).Select(match => match.Value)
                .SequenceEqual(Numbers.Matches(candidate).Select(match => match.Value)))
            return 0;

        // Levenshtein edit distance using one row.
        var row = new int[candidate.Length + 1];
        for (int j = 0; j < row.Length; j++)
            row[j] = j;

        for (int i = 1; i <= saved.Length; i++)
        {
            int diagonal = row[0];
            row[0] = i;
            for (int j = 1; j < row.Length; j++)
            {
                int above = row[j];
                int substitution = diagonal + (saved[i - 1] == candidate[j - 1] ? 0 : 1);
                row[j] = Math.Min(substitution, 1 + Math.Min(above, row[j - 1]));
                diagonal = above;
            }
        }

        return 1 - (double)row[^1] / length;
    }

    private static bool IsValidatedHandleMatch(SlotState saved, WindowInfo window)
    {

        if ((saved.LastBindingIdentity ?? saved.Identity) is not
                {
                    Handle: long savedHandle
                } savedIdentity ||
            window.Identity is not
                {
                    Handle: long currentHandle
                } currentIdentity)
        {
            return false;
        }

        if (savedHandle == 0 || savedHandle != currentHandle ||
            savedHandle != window.Handle.ToInt64() ||
            !IsSameProcessInstance(savedIdentity, currentIdentity) ||
            !MatchesAppEvidence(saved, window, out _) ||
            !MatchesStoredStrongFields(savedIdentity, currentIdentity))
        {
            return false;
        }

        // A saved HWND may have been reused by the same process while unobserved.
        string savedTitle = NormalizeTitle(saved.Title, saved.ProcessName);
        return IsMeaningfulTitle(savedTitle) &&
            string.Equals(savedTitle, NormalizeTitle(window.Title, window.ProcessName), StringComparison.Ordinal);
    }

    internal static bool IsSameProcessInstance(WindowIdentity saved, WindowIdentity current) =>
        saved.ProcessId is > 0 &&
        saved.ProcessId == current.ProcessId &&
        saved.ProcessStartTimeUtcTicks is > 0 &&
        saved.ProcessStartTimeUtcTicks == current.ProcessStartTimeUtcTicks;

    private static bool IsReusedSavedHandle(WindowIdentity previous, WindowInfo candidate) =>
        previous.Handle is long handle && handle != 0 && candidate.Handle.ToInt64() == handle &&
        candidate.Identity is { } current && IsSameProcessInstance(previous, current);

    private static bool MatchesAppEvidence(SlotState saved, WindowInfo window, out bool weakened)
    {
        weakened = false;
        if (!string.Equals(saved.ProcessName, window.ProcessName, StringComparison.OrdinalIgnoreCase) ||
            saved.Identity is not WindowIdentity savedIdentity ||
            !HasStrongEvidence(savedIdentity) ||
            window.Identity is not WindowIdentity windowIdentity ||
            (!string.Equals(savedIdentity.ExecutablePath, windowIdentity.ExecutablePath, StringComparison.OrdinalIgnoreCase) &&
             !PackageExecutableIdentity.Matches(savedIdentity.ExecutablePath, windowIdentity.ExecutablePath,
                 windowIdentity.PackageFullName, windowIdentity.PackageFamilyName)) ||
            !ClassesMatch(savedIdentity.WindowClassName, windowIdentity.WindowClassName))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(savedIdentity.AppUserModelId) &&
            !string.IsNullOrWhiteSpace(windowIdentity.AppUserModelId) &&
            !string.Equals(savedIdentity.AppUserModelId, windowIdentity.AppUserModelId, StringComparison.Ordinal))
            return false;

        if (!string.IsNullOrWhiteSpace(saved.LastBindingIdentity?.AppUserModelId) &&
            !string.IsNullOrWhiteSpace(windowIdentity.AppUserModelId) &&
            !string.Equals(saved.LastBindingIdentity.AppUserModelId, windowIdentity.AppUserModelId, StringComparison.Ordinal))
            return false;

        weakened = IsWeakenedIdentity(savedIdentity, windowIdentity) || HasMissingId(saved, windowIdentity);
        return true;
    }

    private static bool HasMissingId(SlotState saved, WindowIdentity current) =>
        string.IsNullOrWhiteSpace(current.AppUserModelId) &&
        (!string.IsNullOrWhiteSpace(saved.Identity?.AppUserModelId) ||
         !string.IsNullOrWhiteSpace(saved.LastBindingIdentity?.AppUserModelId));

    private static bool IsWeakenedIdentity(WindowIdentity saved, WindowIdentity current) =>
        !string.Equals(saved.WindowClassName, current.WindowClassName, StringComparison.Ordinal) ||
        (!string.IsNullOrWhiteSpace(saved.AppUserModelId) && string.IsNullOrWhiteSpace(current.AppUserModelId));

    private static bool ClassesMatch(string saved, string current)
    {
        if (string.Equals(saved, current, StringComparison.Ordinal))
            return true;

        static string? WpfPrefix(string value)
        {
            if (string.IsNullOrEmpty(value) ||
                !value.StartsWith("HwndWrapper[", StringComparison.Ordinal) || !value.EndsWith(']'))
                return null;
            int lastSeparator = value.LastIndexOf(';');
            int firstSeparator = value.IndexOf(';');
            if (firstSeparator <= "HwndWrapper[".Length ||
                firstSeparator == lastSeparator ||
                value.IndexOf(';', firstSeparator + 1) != lastSeparator ||
                !Guid.TryParseExact(value.AsSpan(lastSeparator + 1, value.Length - lastSeparator - 2), "D", out _))
                return null;
            return value[..(lastSeparator + 1)];
        }

        string? savedPrefix = WpfPrefix(saved);
        return savedPrefix != null && string.Equals(savedPrefix, WpfPrefix(current), StringComparison.Ordinal);
    }

    private static bool MatchesStoredStrongFields(WindowIdentity saved, WindowIdentity? current)
    {
        if (current == null)
            return false;

        return (string.IsNullOrWhiteSpace(saved.ExecutablePath) ||
                string.Equals(saved.ExecutablePath, current.ExecutablePath, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrWhiteSpace(saved.WindowClassName) || ClassesMatch(saved.WindowClassName, current.WindowClassName)) &&
            (string.IsNullOrWhiteSpace(saved.AppUserModelId) ||
                string.IsNullOrWhiteSpace(current.AppUserModelId) ||
                string.Equals(saved.AppUserModelId, current.AppUserModelId, StringComparison.Ordinal));
    }

    private static bool HasStrongEvidence(WindowIdentity? identity) =>
        identity != null &&
        !string.IsNullOrWhiteSpace(identity.ExecutablePath) &&
        !string.IsNullOrWhiteSpace(identity.WindowClassName);
}
