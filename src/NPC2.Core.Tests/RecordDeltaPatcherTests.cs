using FluentAssertions;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Records;
using Mutagen.Bethesda.Skyrim;
using NPC2.Core.Models;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests;

public sealed class RecordDeltaPatcherTests
{
    private static Armor BuildArmor(string maleModel, string femaleModel)
    {
        var mod = new SkyrimMod(ModKey.FromFileName("Delta.esp"), SkyrimRelease.SkyrimSE);
        Armor armor = mod.Armors.AddNew("DeltaArmor");
        armor.WorldModel = new GenderedItem<ArmorModel?>(
            new ArmorModel { Model = new Model { File = maleModel } },
            new ArmorModel { Model = new Model { File = femaleModel } });
        return armor;
    }

    [Fact]
    public void UnchangedGenderedWorldModelIsNotADiff()
    {
        Armor donor = BuildArmor("Clothes\\M.nif", "Clothes\\F.nif");
        donor.Value = 9;
        Armor baseline = BuildArmor("Clothes\\M.nif", "Clothes\\F.nif");

        IReadOnlyList<RecordDeltaPatcher.PropertyDiff> diffs =
            new RecordDeltaPatcher(new Settings()).GetPropertyDiffs(donor, baseline, donor, donor.FormKey.ModKey);

        diffs.Select(d => d.PropertyName).Should().Contain(nameof(Armor.Value))
            .And.NotContain(nameof(Armor.WorldModel));
    }

    [Fact]
    public void ChangedGenderedWorldModelIsADiff()
    {
        Armor donor = BuildArmor("Clothes\\M.nif", "Clothes\\Changed.nif");
        Armor baseline = BuildArmor("Clothes\\M.nif", "Clothes\\F.nif");

        IReadOnlyList<RecordDeltaPatcher.PropertyDiff> diffs =
            new RecordDeltaPatcher(new Settings()).GetPropertyDiffs(donor, baseline, donor, donor.FormKey.ModKey);

        diffs.Select(d => d.PropertyName).Should().Contain(nameof(Armor.WorldModel));
    }
}
