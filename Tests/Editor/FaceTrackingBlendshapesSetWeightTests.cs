#if FEC_VRCSDK_3_10_6_OR_NEWER
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MitarashiDango.FacialExpressionController.Editor.Builders;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase;

namespace MitarashiDango.FacialExpressionController.Editor.Tests
{
    public sealed class FaceTrackingBlendshapesSetWeightTests
    {
        private const string NeutralWeights = "A=1, B=0.5";
        private const string ExpressionWeights = "A=0, B=0.25";
        private const string OverriddenWeights = "A=0.75, B=0.25";
        private const string FistWeights = "A=0.75, B=0";
        private const string FistState = "Gesture Facial Expression (Fist)/";
        private const string SelectedState = "Selected Facial Expression Group (1 ~ 2)/Selected Facial Expression ";
        private const string OnlySelectedState = "Selected Facial Expression Group (1 ~ 1)/Selected Facial Expression (1)";
        private const string TrackingControl = "VRCAnimatorTrackingControl";
        private const string TrackingControlAndFaceTracking = "VRCAnimatorTrackingControl, VRCAnimatorFaceTrackingBlendshapesSet";

        private readonly List<Object> _temporaryObjects = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            for (var i = _temporaryObjects.Count - 1; i >= 0; i--)
            {
                if (_temporaryObjects[i] != null && !EditorUtility.IsPersistent(_temporaryObjects[i]))
                {
                    Object.DestroyImmediate(_temporaryObjects[i]);
                }
            }

            _temporaryObjects.Clear();
        }

        [Test]
        public void ApplyLayer_AddsBehaviourWithEveryControlledSetToEveryState()
        {
            var fec = CreateFecWithExpressions();

            var states = BuildLayerStates(fec);

            Assert.That(states.Count, Is.EqualTo(34), "Inactive, Dance Mode, AFK, Neutral, 7 gestures * 4 states and 2 selected facial expressions");
            Assert.That(states.Values.Select(DescribeSetNames), Has.All.EqualTo("A, B"));
            Assert.That(states.Values.SelectMany(GetBlendSets).Select(blendSet => blendSet.type), Has.All.EqualTo(VRC_AnimatorFaceTrackingBlendshapesSet.SourceType.Value));
        }

        [TestCase("Inactive", "VRCAnimatorFaceTrackingBlendshapesSet")]
        [TestCase("AFK", "VRCAnimatorFaceTrackingBlendshapesSet")]
        [TestCase("Dance Mode", TrackingControlAndFaceTracking)]
        [TestCase("Neutral", TrackingControlAndFaceTracking)]
        [TestCase(FistState + "Left Gesture", TrackingControlAndFaceTracking)]
        [TestCase(SelectedState + "(1)", TrackingControlAndFaceTracking)]
        public void ApplyLayer_AddsBehaviourAfterExistingBehaviours(string statePath, string expectedBehaviours)
        {
            var fec = CreateFecWithExpressions();

            var states = BuildLayerStates(fec);

            Assert.That(DescribeBehaviourTypes(states[statePath]), Is.EqualTo(expectedBehaviours));
        }

        [TestCase("Inactive", NeutralWeights)]
        [TestCase("Dance Mode", NeutralWeights)]
        [TestCase("AFK", NeutralWeights)]
        [TestCase("Neutral", NeutralWeights)]
        [TestCase(FistState + "Left Gesture", FistWeights)]
        [TestCase(FistState + "Left Gesture (Fixed)", FistWeights)]
        [TestCase(FistState + "Right Gesture", FistWeights)]
        [TestCase(FistState + "Right Gesture (Fixed)", FistWeights)]
        [TestCase("Gesture Facial Expression (2)/Left Gesture", NeutralWeights)]
        [TestCase(SelectedState + "(1)", ExpressionWeights)]
        [TestCase(SelectedState + "(2)", NeutralWeights)]
        public void ApplyLayer_SetsWeightOfEachState(string statePath, string expectedWeights)
        {
            var fec = CreateFecWithExpressions();

            var states = BuildLayerStates(fec);

            Assert.That(DescribeWeights(states[statePath]), Is.EqualTo(expectedWeights));
        }

        [TestCase(-0.1f, 0f)]
        [TestCase(0f, 0f)]
        [TestCase(0.1f, 10f)]
        [TestCase(0.01f, 100f)]
        [TestCase(0.005f, 100f)]
        public void ApplyLayer_DerivesLerpSpeedFromTransitionDuration(float transitionDuration, float expectedLerpSpeed)
        {
            var fec = CreateFecWithExpressions();
            fec.transitionDuration = transitionDuration;

            var states = BuildLayerStates(fec);

            Assert.That(GetBlendSets(states["Neutral"]).Select(blendSet => blendSet.lerpSpeed), Is.EqualTo(new[] { expectedLerpSpeed, expectedLerpSpeed }).Within(0.0001f));
            Assert.That(GetBlendSets(states[SelectedState + "(1)"]).Select(blendSet => blendSet.lerpSpeed), Is.EqualTo(new[] { expectedLerpSpeed, expectedLerpSpeed }).Within(0.0001f));
        }

        [TestCase(64, new[] { 64 })]
        [TestCase(65, new[] { 64, 1 })]
        public void ApplyLayer_SplitsBehavioursEvery64Sets(int setCount, int[] expectedSetCounts)
        {
            var fec = CreateFec();
            fec.controlFaceTrackingWeights = true;
            fec.faceTrackingBlendshapesSets = Enumerable.Range(1, setCount)
                .Select(number => Setting($"Set {number}", 1f, 0f))
                .ToList();

            var behaviours = GetFaceTrackingBehaviours(BuildLayerStates(fec)["Neutral"]);

            Assert.That(behaviours.Select(behaviour => behaviour.blendSets.Count), Is.EqualTo(expectedSetCounts));
            Assert.That(
                behaviours.SelectMany(behaviour => behaviour.blendSets).Select(blendSet => blendSet.blendshapesSetName),
                Is.EqualTo(fec.faceTrackingBlendshapesSets.Select(setting => setting.blendshapesSetName)));
        }

        [TestCase(false, "A")]
        [TestCase(true)]
        [TestCase(true, "")]
        public void ApplyLayer_WithoutControlledSets_AddsNoBehaviours(bool controlFaceTrackingWeights, params string[] setNames)
        {
            var fec = CreateFecWithExpressions();
            fec.controlFaceTrackingWeights = controlFaceTrackingWeights;
            fec.faceTrackingBlendshapesSets = setNames.Select(name => Setting(name, 1f, 0f)).ToList();

            var states = BuildLayerStates(fec);

            Assert.That(states.Values.SelectMany(GetFaceTrackingBehaviours), Is.Empty);
            Assert.That(DescribeBehaviourTypes(states["Inactive"]), Is.Empty);
            Assert.That(DescribeBehaviourTypes(states["AFK"]), Is.Empty);
            Assert.That(DescribeBehaviourTypes(states["Dance Mode"]), Is.EqualTo(TrackingControl));
            Assert.That(DescribeBehaviourTypes(states["Neutral"]), Is.EqualTo(TrackingControl));
            Assert.That(DescribeBehaviourTypes(states[FistState + "Left Gesture"]), Is.EqualTo(TrackingControl));
            Assert.That(DescribeBehaviourTypes(states[SelectedState + "(1)"]), Is.EqualTo(TrackingControl));
        }

        [Test]
        public void ApplyLayer_IgnoresEmptyNamesAndUsesFirstEntryOfDuplicateNames()
        {
            var fec = CreateFecWithDuplicateAndUnknownNames();

            var states = BuildLayerStates(fec);

            Assert.That(DescribeWeights(states["Neutral"]), Is.EqualTo(NeutralWeights));
            Assert.That(DescribeWeights(states[OnlySelectedState]), Is.EqualTo(OverriddenWeights));
        }

        [Test]
        public void WarnSettingIssues_DuplicateAndUnknownNames_WarnsOncePerIssue()
        {
            var fec = CreateFecWithDuplicateAndUnknownNames();
            var descriptor = CreateDescriptor(true, "A", "B");

            var warnings = CaptureFacialExpressionControllerWarnings(() => FaceTrackingBlendshapesSetBehaviourBuilder.WarnSettingIssues(fec, descriptor));

            Assert.That(warnings, Is.EqualTo(new[]
            {
                "[FacialExpressionController] The list of controlled blendshapes sets contains duplicate names. Only the first entry of each name is used: A",
                "[FacialExpressionController] The face tracking weights of the facial expression \"Smile\" contain duplicate blendshapes set names. Only the first entry of each name is used: A",
                "[FacialExpressionController] The face tracking weights of the facial expression \"Smile\" contain blendshapes sets that are not in the list of controlled blendshapes sets. These entries are ignored: C",
            }));
        }

        [Test]
        public void WarnSettingIssues_SamePresetListedTwice_WarnsOncePerIssue()
        {
            var fec = CreateFec();
            fec.controlFaceTrackingWeights = true;
            fec.faceTrackingBlendshapesSets = new List<FaceTrackingBlendshapesSetSetting> { Setting("A", 1f, 0f) };
            var preset = Track(ScriptableObject.CreateInstance<FacialExpressionGesturePreset>());
            preset.fist = Expression("Fist", CreateClip("Fist"), Weight("A", 0.75f), Weight("A", 0.3f), Weight("C", 1f));
            fec.facialExpressionGesturePresets = new List<FacialExpressionGesturePreset> { preset, preset };
            var descriptor = CreateDescriptor(true, "A");

            var warnings = CaptureFacialExpressionControllerWarnings(() => FaceTrackingBlendshapesSetBehaviourBuilder.WarnSettingIssues(fec, descriptor));

            Assert.That(warnings, Is.EqualTo(new[]
            {
                "[FacialExpressionController] The face tracking weights of the facial expression \"Fist\" contain duplicate blendshapes set names. Only the first entry of each name is used: A",
                "[FacialExpressionController] The face tracking weights of the facial expression \"Fist\" contain blendshapes sets that are not in the list of controlled blendshapes sets. These entries are ignored: C",
            }));
        }

        [Test]
        public void WarnSettingIssues_ValidSettings_DoesNotWarn()
        {
            var fec = CreateFecWithExpressions();
            var descriptor = CreateDescriptor(true, "A", "B");

            var warnings = CaptureFacialExpressionControllerWarnings(() => FaceTrackingBlendshapesSetBehaviourBuilder.WarnSettingIssues(fec, descriptor));

            Assert.That(warnings, Is.Empty);
        }

        [TestCase(false, "A")]
        [TestCase(true, "")]
        public void WarnSettingIssues_WithoutControlledSets_DoesNotWarn(bool controlFaceTrackingWeights, string setName)
        {
            var fec = CreateFec();
            fec.controlFaceTrackingWeights = controlFaceTrackingWeights;
            fec.faceTrackingBlendshapesSets = new List<FaceTrackingBlendshapesSetSetting> { Setting(setName, 1f, 0f), Setting(setName, 1f, 0f) };
            SetGroup(fec, Expression("Smile", CreateClip("Smile"), Weight("C", 1f)));
            var descriptor = CreateDescriptor(false);

            var warnings = CaptureFacialExpressionControllerWarnings(() => FaceTrackingBlendshapesSetBehaviourBuilder.WarnSettingIssues(fec, descriptor));

            Assert.That(warnings, Is.Empty);
        }

        [Test]
        public void WarnSettingIssues_FaceTrackingDisabledInDescriptor_Warns()
        {
            var fec = CreateFecWithExpressions();
            var descriptor = CreateDescriptor(false, "A", "B");

            var warnings = CaptureFacialExpressionControllerWarnings(() => FaceTrackingBlendshapesSetBehaviourBuilder.WarnSettingIssues(fec, descriptor));

            Assert.That(warnings, Is.EqualTo(new[]
            {
                "[FacialExpressionController] Face tracking is disabled in the avatar descriptor. The weights of the controlled blendshapes sets are set, but they have no effect while face tracking is disabled.",
            }));
        }

        [TestCase("A, B")]
        [TestCase("A", "B", "X")]
        public void WarnSettingIssues_SetsMissingFromDescriptor_WarnsWithTheirNames(string expectedMissingNames, params string[] descriptorSetNames)
        {
            var fec = CreateFecWithExpressions();
            var descriptor = CreateDescriptor(true, descriptorSetNames);

            var warnings = CaptureFacialExpressionControllerWarnings(() => FaceTrackingBlendshapesSetBehaviourBuilder.WarnSettingIssues(fec, descriptor));

            Assert.That(warnings, Is.EqualTo(new[]
            {
                "[FacialExpressionController] The following controlled blendshapes sets are not defined in the face tracking settings of the avatar descriptor. Their weights are set anyway: " + expectedMissingNames,
            }));
        }

        private FacialExpressionController CreateFecWithExpressions()
        {
            var fec = CreateFec();
            fec.controlFaceTrackingWeights = true;
            fec.faceTrackingBlendshapesSets = new List<FaceTrackingBlendshapesSetSetting>
            {
                Setting("A", 1f, 0f),
                Setting("B", 0.5f, 0.25f),
            };

            var preset = Track(ScriptableObject.CreateInstance<FacialExpressionGesturePreset>());
            preset.fist = Expression("Fist", CreateClip("Fist"), Weight("A", 0.75f), Weight("B", 0f));
            fec.facialExpressionGesturePresets = new List<FacialExpressionGesturePreset> { preset };

            SetGroup(fec, Expression("Smile", CreateClip("Smile")), Expression("Without Motion", null, Weight("A", 0.75f), Weight("C", 1f)));
            return fec;
        }

        private FacialExpressionController CreateFecWithDuplicateAndUnknownNames()
        {
            var fec = CreateFec();
            fec.controlFaceTrackingWeights = true;
            fec.faceTrackingBlendshapesSets = new List<FaceTrackingBlendshapesSetSetting>
            {
                Setting("", 0.3f, 0.3f),
                Setting("A", 1f, 0f),
                Setting("A", 0.3f, 0.3f),
                Setting("B", 0.5f, 0.25f),
            };
            SetGroup(fec, Expression("Smile", CreateClip("Smile"), Weight("", 0.3f), Weight("A", 0.75f), Weight("A", 0.3f), Weight("C", 1f)));
            return fec;
        }

        private FacialExpressionController CreateFec()
        {
            var root = Track(new GameObject("FecFaceTrackingTestAvatar"));
            var fecObject = new GameObject("FacialExpressionController");
            fecObject.transform.SetParent(root.transform, false);
            var fec = fecObject.AddComponent<FacialExpressionController>();
            fec.generateDefaultFacialExpressionAnimation = false;
            fec.transitionDuration = 0.1f;
            fec.facialExpressionGesturePresets = new List<FacialExpressionGesturePreset>();
            fec.facialExpressionGroups = new List<FacialExpressionGroup>();
            return fec;
        }

        private VRCAvatarDescriptor CreateDescriptor(bool enableFaceTracking, params string[] setNames)
        {
            var descriptor = Track(new GameObject("FecFaceTrackingTestDescriptor")).AddComponent<VRCAvatarDescriptor>();
            descriptor.enableFaceTracking = enableFaceTracking;
            descriptor.faceTrackingBlendshapesSetList = setNames
                .Select(name => new VRCAvatarDescriptor.FaceTrackingBlendshapesSet { setName = name })
                .ToList();
            return descriptor;
        }

        private void SetGroup(FacialExpressionController fec, params FacialExpression[] facialExpressions)
        {
            var group = Track(ScriptableObject.CreateInstance<FacialExpressionGroup>());
            group.facialExpressions = facialExpressions.ToList();
            fec.facialExpressionGroups = new List<FacialExpressionGroup> { group };
        }

        private static FaceTrackingBlendshapesSetSetting Setting(string name, float neutralWeight, float expressionWeight)
        {
            return new FaceTrackingBlendshapesSetSetting { blendshapesSetName = name, neutralWeight = neutralWeight, expressionWeight = expressionWeight };
        }

        private static FaceTrackingBlendshapesSetWeight Weight(string name, float weight)
        {
            return new FaceTrackingBlendshapesSetWeight { blendshapesSetName = name, weight = weight };
        }

        private static FacialExpression Expression(string name, Motion motion, params FaceTrackingBlendshapesSetWeight[] weights)
        {
            return new FacialExpression { facialExpressionName = name, motion = motion, faceTrackingBlendshapesSetWeights = weights.ToList() };
        }

        private AnimationClip CreateClip(string name)
        {
            var clip = Track(new AnimationClip { name = name });
            clip.SetCurve("Body", typeof(SkinnedMeshRenderer), "blendShape.X", AnimationCurve.Constant(0f, 1f, 100f));
            return clip;
        }

        private Dictionary<string, AnimatorState> BuildLayerStates(FacialExpressionController fec)
        {
            var buildMotions = FacialExpressionBuildMotions.Create(fec.transform.parent.gameObject, fec);
            var blank = Track(new AnimationClip { name = "blank" });
            var controller = Track(new AnimatorController { name = "FecFaceTrackingTestController" });
            controller.AddLayer(new ApplyFacialExpressionLayerBuilder(blank, fec, buildMotions).Build());
            _temporaryObjects.AddRange(EditorUtility.CollectDependencies(new Object[] { controller }));

            var states = new Dictionary<string, AnimatorState>();
            CollectStates(controller.layers.Single().stateMachine, "", states);
            return states;
        }

        private static void CollectStates(AnimatorStateMachine stateMachine, string prefix, Dictionary<string, AnimatorState> states)
        {
            foreach (var child in stateMachine.states)
            {
                states.Add(prefix + child.state.name, child.state);
            }

            foreach (var child in stateMachine.stateMachines)
            {
                CollectStates(child.stateMachine, child.stateMachine.name + "/", states);
            }
        }

        private static List<VRCAnimatorFaceTrackingBlendshapesSet> GetFaceTrackingBehaviours(AnimatorState state)
        {
            return state.behaviours.OfType<VRCAnimatorFaceTrackingBlendshapesSet>().ToList();
        }

        private static IEnumerable<VRC_AnimatorFaceTrackingBlendshapesSet.BlendSet> GetBlendSets(AnimatorState state)
        {
            return GetFaceTrackingBehaviours(state).SelectMany(behaviour => behaviour.blendSets);
        }

        private static string DescribeSetNames(AnimatorState state)
        {
            return string.Join(", ", GetBlendSets(state).Select(blendSet => blendSet.blendshapesSetName));
        }

        private static string DescribeWeights(AnimatorState state)
        {
            return string.Join(", ", GetBlendSets(state).Select(blendSet => $"{blendSet.blendshapesSetName}={blendSet.weight.ToString(CultureInfo.InvariantCulture)}"));
        }

        private static string DescribeBehaviourTypes(AnimatorState state)
        {
            return string.Join(", ", state.behaviours.Select(behaviour => behaviour.GetType().Name));
        }

        private static List<string> CaptureFacialExpressionControllerWarnings(System.Action action)
        {
            var messages = new List<string>();

            void OnLogMessageReceived(string condition, string stackTrace, LogType type)
            {
                if (type == LogType.Warning && condition.StartsWith("[FacialExpressionController]", System.StringComparison.Ordinal))
                {
                    messages.Add(condition);
                }
            }

            Application.logMessageReceived += OnLogMessageReceived;
            try
            {
                action();
            }
            finally
            {
                Application.logMessageReceived -= OnLogMessageReceived;
            }

            return messages;
        }

        private T Track<T>(T instance) where T : Object
        {
            _temporaryObjects.Add(instance);
            return instance;
        }
    }
}
#endif
