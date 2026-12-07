using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
#if FEC_VRCSDK_3_10_6_OR_NEWER
using VRC.SDKBase;
#endif

namespace MitarashiDango.FacialExpressionController.Editor.Builders
{
    internal sealed class FaceTrackingBlendshapesSetBehaviourBuilder
    {
        private const int MaxBlendSetsPerBehaviour = 64;
        private const float MaxLerpSpeed = 100f;

        private readonly List<FaceTrackingBlendshapesSetSetting> _settings;
        private readonly float _lerpSpeed;

        public FaceTrackingBlendshapesSetBehaviourBuilder(FacialExpressionController fec)
        {
            _settings = fec.controlFaceTrackingWeights
                ? GetEffectiveSettings(fec)
                : new List<FaceTrackingBlendshapesSetSetting>();
            _lerpSpeed = fec.transitionDuration > 0f ? Mathf.Min(1f / fec.transitionDuration, MaxLerpSpeed) : 0f;
        }

        public StateMachineBehaviour[] BuildNeutralBehaviours()
        {
            var weights = _settings
                .Select(setting => (setting.blendshapesSetName, setting.neutralWeight))
                .ToList();
            return CreateBehaviours(weights, _lerpSpeed);
        }

        public StateMachineBehaviour[] BuildExpressionBehaviours(FacialExpression facialExpression)
        {
            var overrides = GetFirstEntries(facialExpression.faceTrackingBlendshapesSetWeights, weight => weight.blendshapesSetName)
                .ToDictionary(weight => weight.blendshapesSetName, weight => weight.weight);
            var weights = _settings
                .Select(setting => (setting.blendshapesSetName, overrides.TryGetValue(setting.blendshapesSetName, out var weight) ? weight : setting.expressionWeight))
                .ToList();
            return CreateBehaviours(weights, _lerpSpeed);
        }

        private static List<FaceTrackingBlendshapesSetSetting> GetEffectiveSettings(FacialExpressionController fec)
        {
            return GetFirstEntries(fec.faceTrackingBlendshapesSets, setting => setting.blendshapesSetName).ToList();
        }

        private static IEnumerable<T> GetFirstEntries<T>(IEnumerable<T> entries, Func<T, string> getName)
        {
            return entries
                .Where(entry => !string.IsNullOrEmpty(getName(entry)))
                .GroupBy(getName)
                .Select(group => group.First());
        }

#if FEC_VRCSDK_3_10_6_OR_NEWER
        public static void WarnSettingIssues(FacialExpressionController fec, VRCAvatarDescriptor avatarDescriptor)
        {
            if (!fec.controlFaceTrackingWeights)
            {
                return;
            }

            var settings = GetEffectiveSettings(fec);
            if (settings.Count == 0)
            {
                return;
            }

            var duplicateNames = GetDuplicateNames(fec.faceTrackingBlendshapesSets.Select(setting => setting.blendshapesSetName));
            if (duplicateNames.Count > 0)
            {
                Debug.LogWarning($"[FacialExpressionController] The list of controlled blendshapes sets contains duplicate names. Only the first entry of each name is used: {string.Join(", ", duplicateNames)}");
            }

            var settingNames = new HashSet<string>(settings.Select(setting => setting.blendshapesSetName));
            var facialExpressions = FacialExpressionBuildUtil.GetFacialExpressions(fec)
                .Where(facialExpression => facialExpression != null && facialExpression.motion != null)
                .Distinct();
            foreach (var facialExpression in facialExpressions)
            {
                WarnFacialExpressionWeightIssues(facialExpression, settingNames);
            }

            if (!avatarDescriptor.enableFaceTracking)
            {
                Debug.LogWarning("[FacialExpressionController] Face tracking is disabled in the avatar descriptor. The weights of the controlled blendshapes sets are set, but they have no effect while face tracking is disabled.");
            }

            var descriptorSetNames = new HashSet<string>(avatarDescriptor.faceTrackingBlendshapesSetList.Select(set => set.setName));
            var missingNames = settings
                .Select(setting => setting.blendshapesSetName)
                .Where(name => !descriptorSetNames.Contains(name))
                .ToList();
            if (missingNames.Count > 0)
            {
                Debug.LogWarning($"[FacialExpressionController] The following controlled blendshapes sets are not defined in the face tracking settings of the avatar descriptor. Their weights are set anyway: {string.Join(", ", missingNames)}");
            }
        }

        private static void WarnFacialExpressionWeightIssues(FacialExpression facialExpression, HashSet<string> settingNames)
        {
            var weightNames = facialExpression.faceTrackingBlendshapesSetWeights
                .Select(weight => weight.blendshapesSetName)
                .ToList();

            var duplicateNames = GetDuplicateNames(weightNames);
            if (duplicateNames.Count > 0)
            {
                Debug.LogWarning($"[FacialExpressionController] The face tracking weights of the facial expression \"{facialExpression.FacialExpressionName}\" contain duplicate blendshapes set names. Only the first entry of each name is used: {string.Join(", ", duplicateNames)}");
            }

            var unknownNames = weightNames
                .Where(name => !string.IsNullOrEmpty(name) && !settingNames.Contains(name))
                .Distinct()
                .ToList();
            if (unknownNames.Count > 0)
            {
                Debug.LogWarning($"[FacialExpressionController] The face tracking weights of the facial expression \"{facialExpression.FacialExpressionName}\" contain blendshapes sets that are not in the list of controlled blendshapes sets. These entries are ignored: {string.Join(", ", unknownNames)}");
            }
        }

        private static List<string> GetDuplicateNames(IEnumerable<string> names)
        {
            return names
                .Where(name => !string.IsNullOrEmpty(name))
                .GroupBy(name => name)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .ToList();
        }

        private static StateMachineBehaviour[] CreateBehaviours(List<(string name, float weight)> weights, float lerpSpeed)
        {
            var behaviours = new List<StateMachineBehaviour>();
            for (var start = 0; start < weights.Count; start += MaxBlendSetsPerBehaviour)
            {
                var behaviour = ScriptableObject.CreateInstance<VRCAnimatorFaceTrackingBlendshapesSet>();
                behaviour.blendSets = weights
                    .Skip(start)
                    .Take(MaxBlendSetsPerBehaviour)
                    .Select(entry => new VRC_AnimatorFaceTrackingBlendshapesSet.BlendSet
                    {
                        type = VRC_AnimatorFaceTrackingBlendshapesSet.SourceType.Value,
                        blendshapesSetName = entry.name,
                        weight = entry.weight,
                        lerpSpeed = lerpSpeed,
                    })
                    .ToList();
                behaviours.Add(behaviour);
            }

            return behaviours.ToArray();
        }
#else
        public static void WarnSettingIssues(FacialExpressionController fec, VRCAvatarDescriptor avatarDescriptor)
        {
            if (fec.controlFaceTrackingWeights)
            {
                Debug.LogWarning("[FacialExpressionController] Controlling the weights of face tracking blendshapes sets requires VRChat SDK 3.10.6 or later. The weights are not set.");
            }
        }

        private static StateMachineBehaviour[] CreateBehaviours(List<(string name, float weight)> weights, float lerpSpeed)
        {
            return new StateMachineBehaviour[0];
        }
#endif
    }
}
