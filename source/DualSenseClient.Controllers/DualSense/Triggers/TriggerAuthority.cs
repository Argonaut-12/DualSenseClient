using DualSenseClient.Controllers.DualSense.Output;

namespace DualSenseClient.Controllers.DualSense.Triggers;

/// <summary>
/// Decides per trigger which effect reaches the controller. In order:
/// <see cref="TriggerOwner.Manual"/>, <see cref="TriggerOwner.AutoProfile"/>,
/// <see cref="TriggerOwner.Profile"/> when it overrides the game, the game's effect, and the
/// profile while the game has none. The game's side is the base: the last block it or any other
/// output path wrote; an off block counts as no effect. Holds state only and never touches the
/// device. Thread safe.
/// </summary>
public sealed class TriggerAuthority
{
    private const int RightOffset = 10;

    private const int LeftOffset = 21;

    private const int BlockLength = 11;

    private readonly Lock _sync = new Lock();

    private readonly TriggerEffectBlock?[] _left = new TriggerEffectBlock?[3];

    private readonly TriggerEffectBlock?[] _right = new TriggerEffectBlock?[3];

    private bool _profileOverridesGame;

    // Fixed buffers: the base is recorded from every audio state block.
    private readonly byte[] _baseLeft = new byte[BlockLength];

    private readonly byte[] _baseRight = new byte[BlockLength];

    /// <summary>
    /// Creates an authority with no owners and both bases off.
    /// </summary>
    public TriggerAuthority()
    {
        TriggerEffectBuilder.Off().CopyTo(_baseLeft, 0);
        TriggerEffectBuilder.Off().CopyTo(_baseRight, 0);
    }

    /// <summary>
    /// Replaces what an owner holds. A null side is left alone by that owner; both null releases
    /// it. An explicit Off block is an owned Off.
    /// </summary>
    /// <param name="owner">The owner.</param>
    /// <param name="left">Effect for L2, or null.</param>
    /// <param name="right">Effect for R2, or null.</param>
    /// <returns>The sides the owner held before this call or holds after it, as allow flags.</returns>
    public ValidFlags Submit(TriggerOwner owner, TriggerEffectBlock? left, TriggerEffectBlock? right)
    {
        int index = (int)owner;
        lock (_sync)
        {
            ValidFlags sides = ValidFlags.None;
            if (left is not null || _left[index] is not null)
            {
                sides |= ValidFlags.AllowLeftTriggerFfb;
            }

            if (right is not null || _right[index] is not null)
            {
                sides |= ValidFlags.AllowRightTriggerFfb;
            }

            _left[index] = Copy(left);
            _right[index] = Copy(right);
            return sides;
        }
    }

    /// <summary>
    /// Replaces what the <see cref="TriggerOwner.Profile"/> owner holds. Profiles are reapplied
    /// often, so an unchanged submission reports no side.
    /// </summary>
    /// <param name="left">Effect for L2, or null.</param>
    /// <param name="right">Effect for R2, or null.</param>
    /// <param name="overrideGame">Whether the profile wins over the game's effect.</param>
    /// <returns>The sides to write, as allow flags.</returns>
    public ValidFlags SubmitProfile(TriggerEffectBlock? left, TriggerEffectBlock? right, bool overrideGame)
    {
        int index = (int)TriggerOwner.Profile;
        lock (_sync)
        {
            bool unchanged = overrideGame == _profileOverridesGame && Same(left, _left[index]) && Same(right, _right[index]);
            _profileOverridesGame = overrideGame;
            return unchanged ? ValidFlags.None : Submit(TriggerOwner.Profile, left, right);
        }
    }

    /// <summary>
    /// For each side the payload's allow flag enables, records its block as the base and replaces
    /// it with the top owner's block. The caller's payload is never modified.
    /// </summary>
    /// <param name="payload">An output state about to be sent.</param>
    /// <returns>The payload itself when nothing is replaced, otherwise a modified copy.</returns>
    public SetStateData Resolve(SetStateData payload)
    {
        bool hasLeft = (payload.ValidFlag0 & ValidFlags.AllowLeftTriggerFfb) != 0;
        bool hasRight = (payload.ValidFlag0 & ValidFlags.AllowRightTriggerFfb) != 0;
        if (!hasLeft && !hasRight)
        {
            return payload;
        }

        lock (_sync)
        {
            if (hasLeft)
            {
                payload.AsSpan().Slice(LeftOffset, BlockLength).CopyTo(_baseLeft);
            }

            if (hasRight)
            {
                payload.AsSpan().Slice(RightOffset, BlockLength).CopyTo(_baseRight);
            }

            TriggerEffectBlock? left = hasLeft ? Top(_left, _baseLeft) : null;
            TriggerEffectBlock? right = hasRight ? Top(_right, _baseRight) : null;
            if (left is null && right is null)
            {
                return payload;
            }

            byte[] raw = new byte[SetStateData.PayloadSize];
            payload.CopyTo(raw, 0);
            left?.CopyTo(raw, LeftOffset);
            right?.CopyTo(raw, RightOffset);
            return new SetStateData(raw, 0);
        }
    }

    /// <summary>
    /// Builds the state that brings the triggers up to date after a change of owners: the allow
    /// flags of the changed sides only, and per side the top owner's block, else the base. It is
    /// already resolved; passing
    /// it through <see cref="Resolve"/> would record an owner's block as the base.
    /// </summary>
    /// <param name="sides">The sides to write, as returned by <see cref="Submit"/>.</param>
    /// <returns>The update state.</returns>
    public SetStateData CreateUpdate(ValidFlags sides)
    {
        lock (_sync)
        {
            byte[] raw = new byte[SetStateData.PayloadSize];
            raw[0] = (byte)sides;
            _baseLeft.CopyTo(raw, LeftOffset);
            _baseRight.CopyTo(raw, RightOffset);
            Top(_left, _baseLeft)?.CopyTo(raw, LeftOffset);
            Top(_right, _baseRight)?.CopyTo(raw, RightOffset);
            return new SetStateData(raw, 0);
        }
    }

    private TriggerEffectBlock? Top(TriggerEffectBlock?[] owners, byte[] game) =>
        owners[(int)TriggerOwner.Manual]
        ?? owners[(int)TriggerOwner.AutoProfile]
        ?? (_profileOverridesGame || IsOff(game) ? owners[(int)TriggerOwner.Profile] : null);

    // Games switch an effect off with either the off mode or an all zero block.
    private static bool IsOff(byte[] block) => block[0] is 0x00 or (byte)TriggerEffectType.Off;

    private static bool Same(TriggerEffectBlock? first, TriggerEffectBlock? second) =>
        first is { } a
            ? second is { } b && a.Mode == b.Mode && a.Parameters.SequenceEqual(b.Parameters)
            : second is null;

    private static TriggerEffectBlock? Copy(TriggerEffectBlock? block)
    {
        if (block is not { } source)
        {
            return null;
        }

        byte[] raw = new byte[BlockLength];
        source.CopyTo(raw, 0);
        return new TriggerEffectBlock(raw, 0);
    }
}