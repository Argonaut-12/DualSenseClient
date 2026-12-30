namespace DualSenseClient.Controllers.DualSense.Triggers;

/// <summary>
/// Owners that take a trigger away from the game and the other base writers, lowest first.
/// </summary>
public enum TriggerOwner
{
    /// <summary>
    /// The effect of the matching auto profile rule.
    /// </summary>
    AutoProfile,

    /// <summary>
    /// The output test on the Customization page.
    /// </summary>
    Manual,

    /// <summary>
    /// The active profile. Ordered by <see cref="TriggerAuthority"/>: below the others, and below the
    /// game too unless the profile overrides it.
    /// </summary>
    Profile
}