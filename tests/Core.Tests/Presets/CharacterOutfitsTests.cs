using IntegratedModManager.Core.Presets;

namespace IntegratedModManager.Core.Tests;

public sealed class CharacterOutfitsTests
{
    private static readonly CharacterOutfitMods Battle = new("Kay", [@"Kay\Armor", @"Weapons\Sword", @"Effects\Fire"]);
    private static readonly CharacterOutfitMods Casual = new("Kay", [@"Kay\Dress", @"Weapons\Umbrella"]);
    private static readonly CharacterOutfitMods Mia = new("Mia", [@"Mia\Coat", @"Effects\Fire"]);

    private static CharacterOutfitChange Change(CharacterOutfitMods outfit, string[] enabled, CharacterOutfitMods[]? all = null, params string[] missing)
        => CharacterOutfits.Change(outfit, all ?? [Battle, Casual], enabled, mod => !missing.Contains(mod));

    [Fact]
    public void ClothesWeaponAndEffectChangeTogether_AndNobodyElsesMods()
    {
        CharacterOutfitChange change = Change(Casual, [@"Kay\Armor", @"Weapons\Sword", @"Effects\Fire", @"Mia\Coat", @"Weapons\Bow"]);
        Assert.Equal([@"Kay\Dress", @"Weapons\Umbrella"], change.Enable);
        Assert.Equal([@"Kay\Armor", @"Weapons\Sword", @"Effects\Fire"], change.Disable);
        // Weapons\Bow is in no outfit of Kay's: not known to be hers, so it stays.
        Assert.Equal([@"Mia\Coat", @"Weapons\Bow", @"Kay\Dress", @"Weapons\Umbrella"], change.After);
        Assert.Empty(change.Shared);
        Assert.False(change.IsCurrent);
    }

    [Fact]
    public void AModAnotherCharactersOutfitUses_StaysEnabledAndIsNamed()
    {
        CharacterOutfitChange change = Change(Casual, [@"kay/armor", @"Effects\Fire", @"Mia\Coat"], [Battle, Casual, Mia]);
        Assert.Equal([@"kay\armor"], change.Disable);
        Assert.Contains(@"Effects\Fire", change.After);
        SharedOutfitMod kept = Assert.Single(change.Shared);
        Assert.True(kept.Kept);
        Assert.Equal([@"Effects\Fire", "Mia"], [kept.Mod, .. kept.Characters]);

        // In the outfit applied, it is named as well, and nothing keeps it from being enabled.
        SharedOutfitMod used = Assert.Single(Change(Battle, [@"Kay\Dress"], [Battle, Casual, Mia]).Shared);
        Assert.False(used.Kept);
        Assert.Equal(@"Effects\Fire", used.Mod);
    }

    [Fact]
    public void AMissingMod_IsNamed_AndKeptInWhatTheRestoreChecks()
    {
        CharacterOutfitChange change = Change(Casual, [@"Kay\Armor"], null, @"Weapons\Umbrella");
        Assert.Equal([@"Weapons\Umbrella"], change.Missing);
        Assert.Equal([@"Kay\Dress"], change.Enable);
        Assert.Contains(@"Weapons\Umbrella", change.After);
        Assert.False(Change(Casual, [@"Kay\Dress"], null, @"Weapons\Umbrella").IsCurrent);
    }

    [Fact]
    public void WornAlready_ItIsCurrent_WhateverOthersWear()
    {
        CharacterOutfitChange change = Change(Casual, [@"Mia\Coat", @"Kay\Dress", @"Weapons\Umbrella"], [Battle, Casual, Mia]);
        Assert.True(change.IsCurrent);
        Assert.Equal([@"Kay\Dress", @"Weapons\Umbrella"], change.Keep);
        // With Kay's armour on top she no longer wears just this outfit.
        Assert.False(Change(Casual, [@"Kay\Armor", @"Kay\Dress", @"Weapons\Umbrella"]).IsCurrent);
    }

    [Fact]
    public void AnEmptyOutfit_TakesOffOnlyTheCharactersMods()
    {
        CharacterOutfitChange change = Change(new("Kay", []), [@"Kay\Armor", @"Weapons\Sword", @"Mia\Coat"]);
        Assert.Equal([@"Kay\Armor", @"Weapons\Sword"], change.Disable);
        Assert.Equal([@"Mia\Coat"], change.After);
    }
}
