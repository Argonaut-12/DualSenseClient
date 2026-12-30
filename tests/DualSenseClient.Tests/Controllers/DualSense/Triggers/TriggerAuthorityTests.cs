using DualSenseClient.Controllers.DualSense.Output;
using DualSenseClient.Controllers.DualSense.Triggers;

namespace DualSenseClient.Tests.Controllers.DualSense.Triggers;

[TestFixture]
public sealed class TriggerAuthorityTests
{
    private const ValidFlags Both = ValidFlags.AllowLeftTriggerFfb | ValidFlags.AllowRightTriggerFfb;

    private static TriggerEffectBlock Block(byte strength) => TriggerEffectBuilder.Feedback(2, strength);

    private static SetStateData Game(byte left, byte right) => new SetStateData
    {
        ValidFlag0 = Both,
        L2TriggerEffect = Block(left),
        R2TriggerEffect = Block(right)
    };

    private static void AssertSides(SetStateData state, TriggerEffectBlock left, TriggerEffectBlock right)
    {
        Assert.Multiple(() =>
        {
            Assert.That(state.AsSpan().Slice(21, 11).ToArray(), Is.EqualTo(Bytes(left)), "L2");
            Assert.That(state.AsSpan().Slice(10, 11).ToArray(), Is.EqualTo(Bytes(right)), "R2");
        });
    }

    private static byte[] Bytes(TriggerEffectBlock block)
    {
        byte[] raw = new byte[11];
        block.CopyTo(raw, 0);
        return raw;
    }

    [Test]
    public void Precedence_IsPerSide()
    {
        TriggerAuthority authority = new TriggerAuthority();
        authority.Submit(TriggerOwner.AutoProfile, Block(2), Block(3));
        authority.Submit(TriggerOwner.Manual, null, Block(4));

        AssertSides(authority.Resolve(Game(7, 8)), Block(2), Block(4));
    }

    [Test]
    public void NullSide_IsLeftToTheBase()
    {
        TriggerAuthority authority = new TriggerAuthority();
        authority.Submit(TriggerOwner.AutoProfile, Block(2), null);

        AssertSides(authority.Resolve(Game(7, 8)), Block(2), Block(8));
    }

    [Test]
    public void Release_FallsBackToTheCurrentBase()
    {
        TriggerAuthority authority = new TriggerAuthority();
        authority.Resolve(Game(7, 8));
        authority.Submit(TriggerOwner.AutoProfile, Block(2), TriggerEffectBuilder.Off());
        AssertSides(authority.CreateUpdate(Both), Block(2), TriggerEffectBuilder.Off());

        authority.Resolve(Game(5, 6));
        ValidFlags changed = authority.Submit(TriggerOwner.AutoProfile, null, null);

        Assert.That(changed, Is.EqualTo(Both));
        AssertSides(authority.CreateUpdate(Both), Block(5), Block(6));
        Assert.That(authority.CreateUpdate(Both).ValidFlag0, Is.EqualTo(Both));
    }

    [Test]
    public void CreateUpdate_WithoutOwnerOrBase_IsOff()
    {
        TriggerAuthority authority = new TriggerAuthority();

        AssertSides(authority.CreateUpdate(Both), TriggerEffectBuilder.Off(), TriggerEffectBuilder.Off());
        Assert.That(authority.Submit(TriggerOwner.Manual, null, null), Is.EqualTo(ValidFlags.None), "nothing held, nothing to send");
    }

    [Test]
    public void SideWithoutFlag_IsNotTouched()
    {
        TriggerAuthority authority = new TriggerAuthority();
        authority.Submit(TriggerOwner.AutoProfile, Block(2), Block(3));
        SetStateData rumbleOnly = new SetStateData
        {
            RumbleLeft = 9
        };

        Assert.That(authority.Resolve(rumbleOnly).AsSpan().ToArray(), Is.EqualTo(rumbleOnly.AsSpan().ToArray()));
    }

    [Test]
    public void Resolve_DoesNotModifyTheCallersPayload_AndBaseDoesNotAliasIt()
    {
        TriggerAuthority authority = new TriggerAuthority();
        authority.Submit(TriggerOwner.AutoProfile, Block(2), Block(3));
        SetStateData game = Game(7, 8);

        authority.Resolve(game);
        AssertSides(game, Block(7), Block(8));

        SetStateData changed = game with
        {
            L2TriggerEffect = Block(1)
        };
        authority.Submit(TriggerOwner.AutoProfile, null, null);
        Assert.That(changed.L2TriggerEffect.Mode, Is.EqualTo(TriggerEffectType.Feedback));
        AssertSides(authority.CreateUpdate(Both), Block(7), Block(8));
    }

    private static SetStateData GameOff(byte mode)
    {
        byte[] block = new byte[11];
        block[0] = mode;
        return new SetStateData
        {
            ValidFlag0 = Both,
            L2TriggerEffect = new TriggerEffectBlock(block, 0),
            R2TriggerEffect = new TriggerEffectBlock(block, 0)
        };
    }

    [TestCase((byte)0x00)]
    [TestCase((byte)0x05)]
    public void ProfileWithoutOverride_AppliesOnlyWhileTheGameIsOff(byte offMode)
    {
        TriggerAuthority authority = new TriggerAuthority();
        authority.SubmitProfile(Block(6), null, false);

        AssertSides(authority.Resolve(Game(7, 8)), Block(7), Block(8));
        SetStateData off = GameOff(offMode);
        AssertSides(authority.Resolve(off), Block(6), off.R2TriggerEffect);
        AssertSides(authority.Resolve(Game(7, 8)), Block(7), Block(8));
    }

    [Test]
    public void FullOrder_PerSide()
    {
        TriggerAuthority authority = new TriggerAuthority();
        authority.SubmitProfile(Block(6), Block(6), true);
        AssertSides(authority.Resolve(Game(7, 8)), Block(6), Block(6));

        authority.Submit(TriggerOwner.AutoProfile, Block(2), null);
        AssertSides(authority.Resolve(Game(7, 8)), Block(2), Block(6));

        authority.Submit(TriggerOwner.Manual, Block(4), null);
        AssertSides(authority.Resolve(Game(7, 8)), Block(4), Block(6));

        authority.SubmitProfile(Block(6), Block(6), false);
        AssertSides(authority.Resolve(Game(7, 8)), Block(4), Block(8));
    }

    [Test]
    public void SubmitProfile_ReportsSidesOnlyWhenSomethingChanges()
    {
        TriggerAuthority authority = new TriggerAuthority();

        Assert.Multiple(() =>
        {
            Assert.That(authority.SubmitProfile(null, null, false), Is.EqualTo(ValidFlags.None));
            Assert.That(authority.SubmitProfile(null, null, true), Is.EqualTo(ValidFlags.None), "nothing to override with");
            Assert.That(authority.SubmitProfile(Block(6), null, true), Is.EqualTo(ValidFlags.AllowLeftTriggerFfb));
            Assert.That(authority.SubmitProfile(Block(6), null, true), Is.EqualTo(ValidFlags.None), "unchanged");
            Assert.That(authority.SubmitProfile(Block(6), null, false), Is.EqualTo(ValidFlags.AllowLeftTriggerFfb), "switch");
            Assert.That(authority.SubmitProfile(null, Block(3), false), Is.EqualTo(Both));
            Assert.That(authority.SubmitProfile(null, null, false), Is.EqualTo(ValidFlags.AllowRightTriggerFfb));
        });
    }
}