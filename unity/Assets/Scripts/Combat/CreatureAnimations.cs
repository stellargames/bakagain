namespace BakAgain.Combat {
    using System;
    using System.Collections.Generic;
    using BakAgain.Core;
    using BakAgain.ResourceManagement;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Animation;
    using ILogger = Microsoft.Extensions.Logging.ILogger;

    /// <summary>
    /// The creature animation rules the game runs with (TASK-1166): <see cref="CreatureAnimationRules.ResourceId"/>
    /// through the resource system, so a mod's <c>DAT/CREATANI.json</c> is merged onto the shipped rules.
    /// Loaded once per game, then checked: a mod may change only timing (<c>Duration</c>, <c>Direction</c>);
    /// the shape of a run must match COMBAT.TBL, and a different shape is a creature package.
    /// </summary>
    public static class CreatureAnimations {
        private static readonly ILogger Logger = LogManager.LoggerFactory.CreateLogger(nameof(CreatureAnimations));
        private static CreatureAnimationRules _rules;
        private static CreatureAnimationRules _shipped;

        /// <summary>
        /// The checked rules; the shipped ones until <see cref="LoadAsync"/> has run. Reading this never counts as
        /// the load, so an early read cannot pin the shipped rules over a mod's.
        /// </summary>
        public static CreatureAnimationRules Rules => _rules ?? (_shipped ??= CreatureAnimationRules.CreateShipped());

        public static async UniTask LoadAsync(IResourceProviderService provider, object owner) {
            if (_rules != null) {
                return;
            }
            CreatureAnimationRules loaded = null;
            string failure = "nothing was served";
            try {
                loaded = await provider.LoadAssetAsync<CreatureAnimationRules>(CreatureAnimationRules.ResourceId, owner);
            } catch (Exception e) {
                failure = e.Message;
            }
            if (loaded == null) {
                Logger.LogWarning("{Id} did not load ({Reason}); using the shipped rules.", CreatureAnimationRules.ResourceId, failure);
            }
            _rules = Validated(loaded ?? CreatureAnimationRules.CreateShipped());
        }

        /// <summary>Drop the loaded rules so the next <see cref="LoadAsync"/> reads them again (with the mods, by
        /// <see cref="ModLayers.Reset"/>).</summary>
        internal static void Forget() => _rules = null;

        /// <summary>
        /// <paramref name="rules"/> with anything a mod may not change, or broke, reset to the shipped value, one
        /// warning per animation and field. Never throws: a bad mod file must not stop a fight.
        /// </summary>
        internal static CreatureAnimationRules Validated(CreatureAnimationRules rules) {
            CreatureAnimationRules shipped = CreatureAnimationRules.CreateShipped();
            rules.Animations ??= new Dictionary<CreatureAnimationKind, AnimationRule>();
            foreach ((CreatureAnimationKind kind, AnimationRule original) in shipped.Animations) {
                if (!rules.Animations.TryGetValue(kind, out AnimationRule rule) || rule == null) {
                    Warn(kind, "the whole animation", "it is missing");
                    rules.Animations[kind] = original;
                    continue;
                }
                if (rule.Slot != original.Slot) {
                    Warn(kind, nameof(rule.Slot), "a mod may change only the timing");
                    rule.Slot = original.Slot;
                }
                if (rule.Bitmap != original.Bitmap) {
                    Warn(kind, nameof(rule.Bitmap), "a mod may change only the timing");
                    rule.Bitmap = original.Bitmap;
                }
                if (rule.FramesPerFacing != original.FramesPerFacing) {
                    Warn(kind, nameof(rule.FramesPerFacing), "a mod may change only the timing");
                    rule.FramesPerFacing = original.FramesPerFacing;
                }
                if (rule.Facings != original.Facings) {
                    Warn(kind, nameof(rule.Facings), "a mod may change only the timing");
                    rule.Facings = original.Facings;
                }
                if (!IsValid(rule.Duration)) {
                    Warn(kind, nameof(rule.Duration),
                        "it must be a number of ms of at least 1, or {Min, Max} of at least 1 with Min <= Max and an optional First");
                    rule.Duration = original.Duration;
                }
            }
            return rules;
        }

        private static bool IsValid(AnimationDuration d) {
            if (d == null) {
                return false;
            }
            if (d.Ms.HasValue) {
                return d.Ms >= 1 && d.First == null && d.Min == null && d.Max == null;
            }
            return d.Min >= 1 && d.Max >= 1 && d.Min <= d.Max && (d.First == null || d.First >= 1);
        }

        private static void Warn(CreatureAnimationKind kind, string field, string why) =>
            Logger.LogWarning("Creature animation rules: {Animation}.{Field} reset to the shipped value; {Why}.",
                kind.ToString(), field, why);
    }
}
