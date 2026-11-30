using System;
using System.Collections.Generic;
using System.Globalization;
using Asparagus.Sdk.Contracts;

namespace Asparagus.Sdk.Contracts
{
    /// <summary>
    /// Target sink for setting, patching, removing, and clearing game state attributes.
    /// </summary>
    public interface IStateSink
    {
        void SetAttribute(string key, Value value);
        void SetAttributes(IReadOnlyDictionary<string, Value> attributes);
        void RemoveAttribute(string key);
        void ClearAttributes();
    }
}

namespace Asparagus.Sdk
{
    /// <summary>
    /// Reusable, chainable batch builder covering all 28 <see cref="StandardAttributes"/> plus custom keys.
    /// Used by <see cref="AsparagusStateApi.Batch"/> and <c>AsparagusSDK.SetAttributes(b =&gt; ...)</c>
    /// to emit a single batched <c>StateRecord</c> patch with zero steady-state dictionary allocations.
    /// </summary>
    public sealed class AsparagusAttributesBatchBuilder
    {
        internal readonly Dictionary<string, Value> Attributes = new Dictionary<string, Value>(16, StringComparer.Ordinal);

        public int Count
        {
            get { return Attributes.Count; }
        }

        internal void Clear()
        {
            Attributes.Clear();
        }

        public AsparagusAttributesBatchBuilder SetGameLevel(string level)
        {
            if (level != null)
            {
                Attributes[StandardAttributes.GameLevel] = Value.FromText(level);
            }
            return this;
        }

        public AsparagusAttributesBatchBuilder SetGameLevel(int level)
        {
            Attributes[StandardAttributes.GameLevel] = Value.FromText(level.ToString(CultureInfo.InvariantCulture));
            return this;
        }

        public AsparagusAttributesBatchBuilder SetTutorialStep(string step)
        {
            if (step != null)
            {
                Attributes[StandardAttributes.TutorialStep] = Value.FromText(step);
            }
            return this;
        }

        public AsparagusAttributesBatchBuilder SetPlayerLevel(double level)
        {
            Attributes[StandardAttributes.PlayerLevel] = Value.FromNumber(level);
            return this;
        }

        public AsparagusAttributesBatchBuilder SetPlayerXp(double xp)
        {
            Attributes[StandardAttributes.PlayerXp] = Value.FromNumber(xp);
            return this;
        }

        public AsparagusAttributesBatchBuilder SetNextPlayerLevelXp(double nextXp)
        {
            Attributes[StandardAttributes.NextPlayerLevelXp] = Value.FromNumber(nextXp);
            return this;
        }

        public AsparagusAttributesBatchBuilder SetPlayerHealth(double current, double? max = null)
        {
            Attributes[StandardAttributes.PlayerHealth] = Value.FromNumber(current);
            if (max.HasValue)
            {
                Attributes[StandardAttributes.MaxPlayerHealth] = Value.FromNumber(max.Value);
            }
            return this;
        }

        public AsparagusAttributesBatchBuilder SetPlayerStamina(double current, double? max = null)
        {
            Attributes[StandardAttributes.PlayerStamina] = Value.FromNumber(current);
            if (max.HasValue)
            {
                Attributes[StandardAttributes.MaxPlayerStamina] = Value.FromNumber(max.Value);
            }
            return this;
        }

        public AsparagusAttributesBatchBuilder SetEquippedWeapon(string weapon)
        {
            if (weapon != null)
            {
                Attributes[StandardAttributes.EquippedWeapon] = Value.FromText(weapon);
            }
            return this;
        }

        public AsparagusAttributesBatchBuilder SetEquippedShield(string shield)
        {
            if (shield != null)
            {
                Attributes[StandardAttributes.EquippedShield] = Value.FromText(shield);
            }
            return this;
        }

        public AsparagusAttributesBatchBuilder SetEquippedArmour(string armour)
        {
            if (armour != null)
            {
                Attributes[StandardAttributes.EquippedArmour] = Value.FromText(armour);
            }
            return this;
        }

        public AsparagusAttributesBatchBuilder SetView(AsparagusView view)
        {
            if (view.IsValid)
            {
                Attributes[StandardAttributes.View] = Value.FromText(view.Value);
            }
            return this;
        }

        public AsparagusAttributesBatchBuilder SetLocation(string location)
        {
            if (location != null)
            {
                Attributes[StandardAttributes.Location] = Value.FromText(location);
            }
            return this;
        }

        public AsparagusAttributesBatchBuilder SetGraphicsQuality(string quality)
        {
            if (quality != null)
            {
                Attributes[StandardAttributes.SettingGraphicsQuality] = Value.FromText(quality);
            }
            return this;
        }

        public AsparagusAttributesBatchBuilder SetMusic(string music)
        {
            if (music != null)
            {
                Attributes[StandardAttributes.SettingMusic] = Value.FromText(music);
            }
            return this;
        }

        public AsparagusAttributesBatchBuilder SetMusicEnabled(bool enabled)
        {
            Attributes[StandardAttributes.SettingMusic] = Value.FromText(enabled ? "on" : "off");
            return this;
        }

        public AsparagusAttributesBatchBuilder SetBannerAdVisible(bool visible)
        {
            Attributes[StandardAttributes.BannerAdVisible] = Value.FromFlag(visible);
            return this;
        }

        public AsparagusAttributesBatchBuilder SetInterstitialAdRateSeconds(double seconds)
        {
            Attributes[StandardAttributes.InterstitialAdRateSeconds] = Value.FromNumber(seconds);
            return this;
        }

        public AsparagusAttributesBatchBuilder SetNoAds(bool noAds)
        {
            Attributes[StandardAttributes.NoAds] = Value.FromFlag(noAds);
            return this;
        }

        public AsparagusAttributesBatchBuilder SetInTutorial(bool inTutorial)
        {
            Attributes[StandardAttributes.InTutorial] = Value.FromFlag(inTutorial);
            return this;
        }

        public AsparagusAttributesBatchBuilder SetWagerAmount(double amount)
        {
            Attributes[StandardAttributes.WagerAmount] = Value.FromNumber(amount);
            return this;
        }

        public AsparagusAttributesBatchBuilder SetPotSize(double size)
        {
            Attributes[StandardAttributes.PotSize] = Value.FromNumber(size);
            return this;
        }

        public AsparagusAttributesBatchBuilder SetGamblingGameStage(string stage)
        {
            if (stage != null)
            {
                Attributes[StandardAttributes.GamblingGameStage] = Value.FromText(stage);
            }
            return this;
        }

        public AsparagusAttributesBatchBuilder SetTotalActiveSaveSlots(int totalSlots)
        {
            Attributes[StandardAttributes.TotalActiveSaveSlots] = Value.FromNumber(totalSlots);
            return this;
        }

        public AsparagusAttributesBatchBuilder SetCurrentSaveSlot(int currentSlot)
        {
            Attributes[StandardAttributes.CurrentSaveSlot] = Value.FromNumber(currentSlot);
            return this;
        }

        public AsparagusAttributesBatchBuilder SetCurrentSaveSlot(string currentSlot)
        {
            if (!string.IsNullOrEmpty(currentSlot))
            {
                Attributes[StandardAttributes.CurrentSaveSlot] = Value.FromText(currentSlot);
            }
            return this;
        }

        public AsparagusAttributesBatchBuilder SetSaveSlots(int currentSlot, int totalSlots)
        {
            Attributes[StandardAttributes.CurrentSaveSlot] = Value.FromNumber(currentSlot);
            Attributes[StandardAttributes.TotalActiveSaveSlots] = Value.FromNumber(totalSlots);
            return this;
        }

        public AsparagusAttributesBatchBuilder SetSaveSlots(string currentSlot, int totalSlots)
        {
            if (!string.IsNullOrEmpty(currentSlot))
            {
                Attributes[StandardAttributes.CurrentSaveSlot] = Value.FromText(currentSlot);
            }
            Attributes[StandardAttributes.TotalActiveSaveSlots] = Value.FromNumber(totalSlots);
            return this;
        }

        public AsparagusAttributesBatchBuilder SetBalance(string currency, double amount)
        {
            if (!string.IsNullOrWhiteSpace(currency))
            {
                Attributes[StandardAttributes.BalanceKey(currency.Trim())] = Value.FromNumber(amount);
            }
            return this;
        }

        public AsparagusAttributesBatchBuilder SetUpgrade(string upgrade, double level)
        {
            if (!string.IsNullOrWhiteSpace(upgrade))
            {
                Attributes[StandardAttributes.UpgradeKey(upgrade.Trim())] = Value.FromNumber(level);
            }
            return this;
        }

        public AsparagusAttributesBatchBuilder SetTemporaryModifier(string modifier, string value)
        {
            if (!string.IsNullOrWhiteSpace(modifier) && value != null)
            {
                Attributes[StandardAttributes.TemporaryModifierKey(modifier.Trim())] = Value.FromText(value);
            }
            return this;
        }

        public AsparagusAttributesBatchBuilder SetCustom(string key, Value value)
        {
            if (!string.IsNullOrEmpty(key))
            {
                Attributes[key] = value;
            }
            return this;
        }

        public AsparagusAttributesBatchBuilder SetCustom(string key, string value)
        {
            if (!string.IsNullOrEmpty(key) && value != null)
            {
                Attributes[key] = Value.FromText(value);
            }
            return this;
        }

        public AsparagusAttributesBatchBuilder SetCustom(string key, double value)
        {
            if (!string.IsNullOrEmpty(key))
            {
                Attributes[key] = Value.FromNumber(value);
            }
            return this;
        }

        public AsparagusAttributesBatchBuilder SetCustom(string key, bool value)
        {
            if (!string.IsNullOrEmpty(key))
            {
                Attributes[key] = Value.FromFlag(value);
            }
            return this;
        }
    }

    /// <summary>
    /// Strongly-typed game state facade exposing single-attribute helpers for all 28
    /// <see cref="StandardAttributes"/> plus zero-allocation <see cref="Batch"/> patches.
    /// </summary>
    public sealed class AsparagusStateApi
    {
        private readonly IStateSink _sink;
        private readonly object _batchLock = new object();
        private readonly AsparagusAttributesBatchBuilder _reusableBuilder = new AsparagusAttributesBatchBuilder();
        private bool _batchInUse;

        public AsparagusStateApi(IStateSink sink)
        {
            _sink = sink;
        }

        public void Batch(Action<AsparagusAttributesBatchBuilder> configure)
        {
            if (_sink == null || configure == null)
            {
                return;
            }

            try
            {
                bool acquiredReusable = false;
                AsparagusAttributesBatchBuilder builder;
                lock (_batchLock)
                {
                    if (!_batchInUse)
                    {
                        _batchInUse = true;
                        acquiredReusable = true;
                        builder = _reusableBuilder;
                    }
                    else
                    {
                        builder = new AsparagusAttributesBatchBuilder();
                    }
                }

                try
                {
                    builder.Clear();
                    configure(builder);
                    if (builder.Attributes.Count > 0)
                    {
                        _sink.SetAttributes(builder.Attributes);
                    }
                }
                finally
                {
                    builder.Clear();
                    if (acquiredReusable)
                    {
                        lock (_batchLock)
                        {
                            _batchInUse = false;
                        }
                    }
                }
            }
            catch
            {
            }
        }

        public void SetGameLevel(string level)
        {
            if (level != null) SafeSet(StandardAttributes.GameLevel, Value.FromText(level));
        }

        public void SetGameLevel(int level)
        {
            SafeSet(StandardAttributes.GameLevel, Value.FromText(level.ToString(CultureInfo.InvariantCulture)));
        }

        public void SetTutorialStep(string step)
        {
            if (step != null) SafeSet(StandardAttributes.TutorialStep, Value.FromText(step));
        }

        public void SetPlayerLevel(double level)
        {
            SafeSet(StandardAttributes.PlayerLevel, Value.FromNumber(level));
        }

        public void SetPlayerXp(double xp)
        {
            SafeSet(StandardAttributes.PlayerXp, Value.FromNumber(xp));
        }

        public void SetNextPlayerLevelXp(double nextXp)
        {
            SafeSet(StandardAttributes.NextPlayerLevelXp, Value.FromNumber(nextXp));
        }

        public void SetPlayerHealth(double current, double? max = null)
        {
            if (max.HasValue)
            {
                Batch(b => b.SetPlayerHealth(current, max));
            }
            else
            {
                SafeSet(StandardAttributes.PlayerHealth, Value.FromNumber(current));
            }
        }

        public void SetPlayerStamina(double current, double? max = null)
        {
            if (max.HasValue)
            {
                Batch(b => b.SetPlayerStamina(current, max));
            }
            else
            {
                SafeSet(StandardAttributes.PlayerStamina, Value.FromNumber(current));
            }
        }

        public void SetEquippedWeapon(string weapon)
        {
            if (weapon != null) SafeSet(StandardAttributes.EquippedWeapon, Value.FromText(weapon));
        }

        public void SetEquippedShield(string shield)
        {
            if (shield != null) SafeSet(StandardAttributes.EquippedShield, Value.FromText(shield));
        }

        public void SetEquippedArmour(string armour)
        {
            if (armour != null) SafeSet(StandardAttributes.EquippedArmour, Value.FromText(armour));
        }

        public void SetView(AsparagusView view)
        {
            if (view.IsValid) SafeSet(StandardAttributes.View, Value.FromText(view.Value));
        }

        public void SetLocation(string location)
        {
            if (location != null) SafeSet(StandardAttributes.Location, Value.FromText(location));
        }

        public void SetGraphicsQuality(string quality)
        {
            if (quality != null) SafeSet(StandardAttributes.SettingGraphicsQuality, Value.FromText(quality));
        }

        public void SetMusic(string music)
        {
            if (music != null) SafeSet(StandardAttributes.SettingMusic, Value.FromText(music));
        }

        public void SetMusicEnabled(bool enabled)
        {
            SafeSet(StandardAttributes.SettingMusic, Value.FromText(enabled ? "on" : "off"));
        }

        public void SetBannerAdVisible(bool visible)
        {
            SafeSet(StandardAttributes.BannerAdVisible, Value.FromFlag(visible));
        }

        public void SetInterstitialAdRateSeconds(double seconds)
        {
            SafeSet(StandardAttributes.InterstitialAdRateSeconds, Value.FromNumber(seconds));
        }

        public void SetNoAds(bool noAds)
        {
            SafeSet(StandardAttributes.NoAds, Value.FromFlag(noAds));
        }

        public void SetInTutorial(bool inTutorial)
        {
            SafeSet(StandardAttributes.InTutorial, Value.FromFlag(inTutorial));
        }

        public void SetWagerAmount(double amount)
        {
            SafeSet(StandardAttributes.WagerAmount, Value.FromNumber(amount));
        }

        public void SetPotSize(double size)
        {
            SafeSet(StandardAttributes.PotSize, Value.FromNumber(size));
        }

        public void SetGamblingGameStage(string stage)
        {
            if (stage != null) SafeSet(StandardAttributes.GamblingGameStage, Value.FromText(stage));
        }

        public void SetTotalActiveSaveSlots(int totalSlots)
        {
            SafeSet(StandardAttributes.TotalActiveSaveSlots, Value.FromNumber(totalSlots));
        }

        public void SetCurrentSaveSlot(int currentSlot)
        {
            SafeSet(StandardAttributes.CurrentSaveSlot, Value.FromNumber(currentSlot));
        }

        public void SetCurrentSaveSlot(string currentSlot)
        {
            if (!string.IsNullOrEmpty(currentSlot)) SafeSet(StandardAttributes.CurrentSaveSlot, Value.FromText(currentSlot));
        }

        public void SetSaveSlots(int currentSlot, int totalSlots)
        {
            Batch(b => b.SetSaveSlots(currentSlot, totalSlots));
        }

        public void SetSaveSlots(string currentSlot, int totalSlots)
        {
            Batch(b => b.SetSaveSlots(currentSlot, totalSlots));
        }

        public void SetBalance(string currency, double amount)
        {
            if (!string.IsNullOrWhiteSpace(currency))
            {
                SafeSet(StandardAttributes.BalanceKey(currency.Trim()), Value.FromNumber(amount));
            }
        }

        public void SetUpgrade(string upgrade, double level)
        {
            if (!string.IsNullOrWhiteSpace(upgrade))
            {
                SafeSet(StandardAttributes.UpgradeKey(upgrade.Trim()), Value.FromNumber(level));
            }
        }

        public void SetTemporaryModifier(string modifier, string value)
        {
            if (!string.IsNullOrWhiteSpace(modifier) && value != null)
            {
                SafeSet(StandardAttributes.TemporaryModifierKey(modifier.Trim()), Value.FromText(value));
            }
        }

        public void RemoveBalance(string currency)
        {
            if (!string.IsNullOrWhiteSpace(currency))
            {
                SafeRemove(StandardAttributes.BalanceKey(currency.Trim()));
            }
        }

        public void RemoveUpgrade(string upgrade)
        {
            if (!string.IsNullOrWhiteSpace(upgrade))
            {
                SafeRemove(StandardAttributes.UpgradeKey(upgrade.Trim()));
            }
        }

        public void RemoveTemporaryModifier(string modifier)
        {
            if (!string.IsNullOrWhiteSpace(modifier))
            {
                SafeRemove(StandardAttributes.TemporaryModifierKey(modifier.Trim()));
            }
        }

        public void Clear()
        {
            if (_sink == null) return;
            try { _sink.ClearAttributes(); } catch { }
        }

        private void SafeSet(string key, Value value)
        {
            if (_sink == null || string.IsNullOrEmpty(key)) return;
            try { _sink.SetAttribute(key, value); } catch { }
        }

        private void SafeRemove(string key)
        {
            if (_sink == null || string.IsNullOrEmpty(key)) return;
            try { _sink.RemoveAttribute(key); } catch { }
        }
    }
}
