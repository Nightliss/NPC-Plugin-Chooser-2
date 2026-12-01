using System.Collections;
using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using NPC2.Core.Models;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests.Unit;

/// <summary>
/// <c>Patcher.SyncTemplateInheritance</c> — keeping the Traits flag and the TPLT link together.
///
/// Regression origin: the patcher set the Traits flag from the donor but never wrote the template
/// link, so an NPC whose chosen appearance is inherited (e.g. Redguard Woman 0B85AB, donated by a
/// High Poly record that inherits from TreasCorpseCommonerRedguardFemale 048117) was written with
/// Traits set and an empty TPLT. That record inherits nothing, and its own head parts then
/// disagree with whatever FaceGen is deployed — which is how it surfaced, as a FaceGen/plugin
/// mismatch on an NPC nobody had touched.
///
/// The method needs no patcher state (AppendLog is null-safe until a UI logger is connected), so
/// these run against an uninitialised instance with in-memory records.
/// </summary>
public class PatcherTemplateInheritanceTests
{
    private static void Sync(Npc target, INpcGetter source) =>
        Reflect.InvokeVoid(Reflect.Uninitialized<Patcher>(), "SyncTemplateInheritance", target, source);

    private static bool HasTraits(INpcGetter npc) =>
        npc.Configuration.TemplateFlags.HasFlag(NpcConfiguration.TemplateFlag.Traits);

    [Fact]
    public void DonorInheritsItsAppearanceFlagAndLinkAreBothWritten()
    {
        // The reported bug: recipient plain, donor templated -> output must carry BOTH.
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc template = MutagenFixtures.NewNpc(mod, "TreasCorpseCommonerRedguardFemale");
        Npc recipient = MutagenFixtures.NewNpc(mod, "RedguardWoman");
        Npc donor = MutagenFixtures.NewNpc(mod, "RedguardWomanHighPoly", traitsTemplate: true, template: template);

        Sync(recipient, donor);

        HasTraits(recipient).Should().BeTrue();
        recipient.Template.FormKey.Should().Be(template.FormKey,
            "a Traits flag with a null template inherits no face at all");
    }

    [Fact]
    public void BothInheritFromDifferentTemplatesLinkFollowsTheDonor()
    {
        // The flag does not change here, so a fix that only ran on flag transitions would miss it.
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc oldTemplate = MutagenFixtures.NewNpc(mod, "OldTemplate");
        Npc newTemplate = MutagenFixtures.NewNpc(mod, "NewTemplate");
        Npc recipient = MutagenFixtures.NewNpc(mod, "Recipient", traitsTemplate: true, template: oldTemplate);
        Npc donor = MutagenFixtures.NewNpc(mod, "Donor", traitsTemplate: true, template: newTemplate);

        Sync(recipient, donor);

        HasTraits(recipient).Should().BeTrue();
        recipient.Template.FormKey.Should().Be(newTemplate.FormKey);
    }

    [Fact]
    public void BothInheritFromTheSameTemplateIsANoOp()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc template = MutagenFixtures.NewNpc(mod, "Template");
        Npc recipient = MutagenFixtures.NewNpc(mod, "Recipient", traitsTemplate: true, template: template);
        Npc donor = MutagenFixtures.NewNpc(mod, "Donor", traitsTemplate: true, template: template);

        Sync(recipient, donor);

        HasTraits(recipient).Should().BeTrue();
        recipient.Template.FormKey.Should().Be(template.FormKey);
    }

    [Fact]
    public void DonorDoesNotInheritFlagIsClearedButTheLinkIsKept()
    {
        // TPLT also drives inventory/AI/faction inheritance whose flags this app never touches,
        // so clearing the link along with the Traits bit would break unrelated behaviour.
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc template = MutagenFixtures.NewNpc(mod, "Template");
        Npc recipient = MutagenFixtures.NewNpc(mod, "Recipient", traitsTemplate: true, template: template);
        Npc donor = MutagenFixtures.NewNpc(mod, "Donor");

        Sync(recipient, donor);

        HasTraits(recipient).Should().BeFalse("the chosen appearance is the donor's own, not an inherited one");
        recipient.Template.FormKey.Should().Be(template.FormKey);
    }

    [Fact]
    public void MalformedDonorTraitsWithNoTemplateLeavesTheRecipientLinkAlone()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc existing = MutagenFixtures.NewNpc(mod, "ExistingTemplate");
        Npc recipient = MutagenFixtures.NewNpc(mod, "Recipient", traitsTemplate: true, template: existing);
        Npc donor = MutagenFixtures.NewNpc(mod, "BrokenDonor", traitsTemplate: true); // flag, no link

        Sync(recipient, donor);

        recipient.Template.FormKey.Should().Be(existing.FormKey, "there was nothing to copy");
    }

    [Fact]
    public void NeitherInheritsNothingIsWritten()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc recipient = MutagenFixtures.NewNpc(mod, "Recipient");
        Npc donor = MutagenFixtures.NewNpc(mod, "Donor");

        Sync(recipient, donor);

        HasTraits(recipient).Should().BeFalse();
        recipient.Template.FormKey.Should().Be(FormKey.Null);
    }

    [Fact]
    public void SkyPatcherSurrogateFlattensAnInheritedAppearanceInsteadOfPassingTheChainOn()
    {
        // Per SkyPatcher's source (github.com/Zzyxz/SkyPatcher npc_patcher.cpp @ main),
        // copyVisualStyle sets the recipient's faceNPC to the surrogate and copies raw fields — it
        // does not walk a template chain. Proven in game, the ENGINE then resolves the surrogate's
        // own Traits chain and loads FaceGen from the TERMINUS's path.
        //
        // That was previously left in place (DeepCopyIn carried the donor's Traits flag + TPLT), but
        // it makes the result load-order-dependent and, worse, not per-NPC: every NPC inheriting
        // from one terminus resolves to that single shared path, so two NPCs given different
        // appearance mods would be forced to look identical. Flattening gives the surrogate the
        // terminus's appearance outright so its own path is authoritative.
        SkyrimMod mod = MutagenFixtures.NewMod("Donor.esp");
        Npc template = MutagenFixtures.NewNpc(mod, "TreasCorpseCommonerRedguardFemale");
        Npc donor = MutagenFixtures.NewNpc(mod, "RedguardWomanHighPoly", traitsTemplate: true, template: template);

        SkyrimMod output = MutagenFixtures.NewMod("NPC.esp");
        EnvironmentStateProvider env = Reflect.Uninitialized<EnvironmentStateProvider>();
        Reflect.SetField(env, "OutputMod", output);

        FormKey recipientFk = MutagenFixtures.Fk("0B85AB:Skyrim.esm");
        // appearanceOnly:false — these tests are about the traits/flattening overlay, not the
        // non-appearance strip (SurrogateAppearanceOnlyTests owns that), so keep it off.
        Npc surrogate = new SurrogateNpcRegistry(env).CreateSurrogate(
            recipientFk, donor, template, appearanceOnly: false, includeOutfit: false);

        HasTraits(surrogate).Should().BeFalse("the surrogate must own its face, not inherit it");
        surrogate.EditorID.Should().Be("RedguardWomanHighPoly_Template");
    }

    [Fact]
    public void SkyPatcherSurrogateWithNoTerminusLeavesTheDonorCopyAlone()
    {
        // An untemplated donor has nothing to flatten; the surrogate is a straight copy.
        SkyrimMod mod = MutagenFixtures.NewMod("Donor.esp");
        Npc donor = MutagenFixtures.NewNpc(mod, "PlainDonor");

        (SkyPatcherInterface _, Npc? surrogate) = NewSurrogate(MutagenFixtures.Fk("0B85AB:Skyrim.esm"), donor);

        HasTraits(surrogate).Should().BeFalse();
        surrogate.EditorID.Should().Be("PlainDonor_Template");
    }

    // ---- SkyPatcher-mode Traits directives ---------------------------------------------------
    //
    // The directive lands on the RECIPIENT (filterByNPCs=recipient) while the appearance arrives
    // through the surrogate, so the two directions are NOT symmetric: clearing the bit stops the
    // recipient inheriting a face the user did not choose, while setting it could only point at
    // the recipient's own template — never the donor's, which SkyPatcher cannot re-point.

    private static (SkyPatcherInterface Sky, Npc Surrogate) NewSurrogate(FormKey recipientFk, INpcGetter donor)
    {
        EnvironmentStateProvider env = Reflect.Uninitialized<EnvironmentStateProvider>();
        Reflect.SetField(env, "OutputMod", MutagenFixtures.NewMod("NPC.esp"));

        var surrogates = new SurrogateNpcRegistry(env);
        var sky = new SkyPatcherInterface(env, surrogates);

        // Null terminus = "the donor does not inherit", which is what these traits-directive tests
        // are about; the flattening path has its own tests below. appearanceOnly:false for the same
        // reason as above — the strip is SurrogateAppearanceOnlyTests' subject, not this file's.
        Npc surrogate = surrogates.CreateSurrogate(recipientFk, donor, null,
            appearanceOnly: false, includeOutfit: false);
        sky.AddNpc(recipientFk);
        return (sky, surrogate);
    }

    /// <summary>Reads back the .ini directives queued for an NPC (NpcContainer/SkyPatcherAction
    /// are private nested types, so this goes through reflection).</summary>
    private static List<string> QueuedActions(SkyPatcherInterface sky, FormKey npcFk)
    {
        IDictionary outputs = Reflect.GetField<System.Collections.IDictionary>(sky, "_outputs");
        object container = outputs[npcFk]!;
        var actions = (System.Collections.IEnumerable)container.GetType().GetProperty("Actions")!.GetValue(container)!;
        var texts = new List<string>();
        foreach (object? action in actions)
        {
            texts.Add((string)action.GetType().GetProperty("Text")!.GetValue(action)!);
        }

        return texts;
    }

    private static List<string> EmitDirectives(INpcGetter recipient, FormKey recipientFk, INpcGetter donor,
        OutputBackend backend = OutputBackend.SkyPatcher)
    {
        (SkyPatcherInterface? sky, Npc? surrogate) = NewSurrogate(recipientFk, donor);
        Patcher patcher = Reflect.Uninitialized<Patcher>();
        Reflect.SetField(patcher, "_skyPatcherInterface", sky);
        Reflect.SetField(patcher, "_settings", new Settings { OutputBackend = backend, RecastMode = RecastMode.Hybrid });
        Reflect.InvokeVoid(patcher, "ApplySkyPatcherDirectives", recipientFk, recipient, surrogate, false);
        return QueuedActions(sky, recipientFk);
    }

    [Fact]
    public void SkyPatcherRecipientInheritsButDonorDoesNotClearsTheFlag()
    {
        // Without this the recipient keeps showing its template's face instead of the chosen mod's.
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc template = MutagenFixtures.NewNpc(mod, "Template");
        Npc recipient = MutagenFixtures.NewNpc(mod, "Recipient", traitsTemplate: true, template: template);
        Npc donor = MutagenFixtures.NewNpc(mod, "Donor");

        EmitDirectives(recipient, recipient.FormKey, donor)
            .Should().Contain("removeTemplateFlags=traits");
    }

    [Fact]
    public void SkyPatcherDonorInheritsButRecipientDoesNotEmitsNoTraitsDirective()
    {
        // Setting the bit could only make the recipient inherit from its OWN template, never the
        // donor's; the inherited face reaches it through faceNPC = surrogate instead.
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc template = MutagenFixtures.NewNpc(mod, "Template");
        Npc recipient = MutagenFixtures.NewNpc(mod, "Recipient");
        Npc donor = MutagenFixtures.NewNpc(mod, "Donor", traitsTemplate: true, template: template);

        EmitDirectives(recipient, recipient.FormKey, donor)
            .Should().NotContain(a => a.Contains("TemplateFlags"));
    }

    private static readonly string[] Expected = new[] { "removeTemplateFlags=traits", "setFlags=female", "race" };

    [Fact]
    public void RecastHybridEmitsRaceButNoAppearanceDirective()
    {
        // Recast's face= copies the female flag and resolves a Traits-templated target itself, and a
        // SkyPatcher appearance directive beside a Recast face flips winner between a new game and a
        // loaded save. Hybrid's ini therefore carries race= but never the gender or traits lines the
        // SkyPatcher backend emits for the same pair.
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc template = MutagenFixtures.NewNpc(mod, "Template");
        Npc recipient = MutagenFixtures.NewNpc(mod, "Recipient", traitsTemplate: true, template: template);
        Npc donor = MutagenFixtures.NewNpc(mod, "Donor", female: true);
        donor.Race.SetTo(MutagenFixtures.Fk("013746:Skyrim.esm"));

        EmitDirectives(recipient, recipient.FormKey, donor)
            .Should().Contain(Expected,
                "the SkyPatcher backend is the control");
        EmitDirectives(recipient, recipient.FormKey, donor, OutputBackend.Recast)
            .Should().Equal("race");
    }

    [Fact]
    public void SkyPatcherTraitsStateMatchesEmitsNoTraitsDirective()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc template = MutagenFixtures.NewNpc(mod, "Template");
        Npc recipient = MutagenFixtures.NewNpc(mod, "Recipient", traitsTemplate: true, template: template);
        Npc donor = MutagenFixtures.NewNpc(mod, "Donor", traitsTemplate: true, template: template);

        EmitDirectives(recipient, recipient.FormKey, donor)
            .Should().NotContain(a => a.Contains("TemplateFlags"));
    }

    [Fact]
    public void TemplateFlagsOtherThanTraitsAreNotDisturbed()
    {
        // Only the Traits bit describes appearance; the rest belong to the recipient's own setup.
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc template = MutagenFixtures.NewNpc(mod, "Template");
        Npc recipient = MutagenFixtures.NewNpc(mod, "Recipient", traitsTemplate: true, template: template);
        recipient.Configuration.TemplateFlags |= NpcConfiguration.TemplateFlag.Inventory;
        Npc donor = MutagenFixtures.NewNpc(mod, "Donor");

        Sync(recipient, donor);

        // Exact equality, so any other bit being cleared as collateral fails here.
        recipient.Configuration.TemplateFlags.Should().Be(NpcConfiguration.TemplateFlag.Inventory);
    }
}
