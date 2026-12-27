using System;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Core;

public enum AbyssHintTarget { None, CloseButton, TouchArea }

public static class AbyssHintPolicy
{
    public const int MaxAttempts = 3;

    internal static bool IsHintFamily(string typeName, string popupName) =>
        typeName == "Project.Outgame.HintBoxPopup" ||
        typeName.StartsWith("Project.Nether.", StringComparison.Ordinal) &&
        (typeName.Contains("HintBox", StringComparison.Ordinal) ||
         popupName.StartsWith("Popup_HintBox", StringComparison.Ordinal));

    public static bool Matches(string scene, string typeName, string popupName,
        bool normalRoot, int controlCount, string? controlName) =>
        scene == "Nether" && normalRoot && controlCount == 1 && controlName == "FullScreenCloseButton" &&
        IsHintFamily(typeName, popupName);

    public static AbyssHintTarget ChooseTarget(bool closeReady, bool verifiedTouch, int attempt)
    {
        if (verifiedTouch && (!closeReady || attempt == 2)) return AbyssHintTarget.TouchArea;
        return closeReady ? AbyssHintTarget.CloseButton : AbyssHintTarget.None;
    }
}
