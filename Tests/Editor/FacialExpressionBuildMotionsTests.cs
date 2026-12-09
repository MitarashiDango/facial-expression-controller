using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using MitarashiDango.FacialExpressionController.Editor.Builders;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.TestTools;
using VRC.SDK3.Avatars.Components;

namespace MitarashiDango.FacialExpressionController.Editor.Tests
{
    public sealed class FacialExpressionBuildMotionsTests
    {
        private const string TemporaryFolderName = "FacialExpressionBuildMotionsTests_Temp";
        private const string WaitClipTargetPath = "__FEC_Internal/__FEC_WaitClipTarget";
        private const float ReleaseDelay = 0.2f;

        private readonly List<Object> _temporaryObjects = new List<Object>();
        private readonly List<string> _assetPaths = new List<string>();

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

            for (var i = _assetPaths.Count - 1; i >= 0; i--)
            {
                AssetDatabase.DeleteAsset(_assetPaths[i]);
            }

            _assetPaths.Clear();
        }

        [Test]
        public void IsConstantCurve_EmptyCurve_ReturnsFalse()
        {
            Assert.That(FacialExpressionBuildMotions.IsConstantCurve(new AnimationCurve(), 0f), Is.False);
            Assert.That(FacialExpressionBuildMotions.IsConstantCurve(null, 0f), Is.False);
        }

        [Test]
        public void IsConstantCurve_SingleKey_ComparesValueOnly()
        {
            var curve = new AnimationCurve(new Keyframe(0f, 30f, 5f, 5f));

            Assert.That(FacialExpressionBuildMotions.IsConstantCurve(curve, 30f), Is.True);
            Assert.That(FacialExpressionBuildMotions.IsConstantCurve(curve, 30.00005f), Is.True);
            Assert.That(FacialExpressionBuildMotions.IsConstantCurve(curve, 30.001f), Is.False);
            Assert.That(FacialExpressionBuildMotions.IsConstantCurve(curve, 0f), Is.False);
        }

        [Test]
        public void IsConstantCurve_MultipleKeys_RequiresSameValuesAndFlatTangents()
        {
            Assert.That(FacialExpressionBuildMotions.IsConstantCurve(AnimationCurve.Constant(0f, 1f, 30f), 30f), Is.True);
            Assert.That(FacialExpressionBuildMotions.IsConstantCurve(AnimationCurve.Constant(0f, 1f, 30f), 0f), Is.False);

            var withinTolerance = new AnimationCurve(new Keyframe(0f, 30f), new Keyframe(1f, 30.00005f));
            Assert.That(FacialExpressionBuildMotions.IsConstantCurve(withinTolerance, 30f), Is.True);

            var differentValues = new AnimationCurve(new Keyframe(0f, 30f), new Keyframe(1f, 31f));
            Assert.That(FacialExpressionBuildMotions.IsConstantCurve(differentValues, 30f), Is.False);

            var nonZeroTangent = new AnimationCurve(new Keyframe(0f, 30f, 0f, 1f), new Keyframe(1f, 30f));
            Assert.That(FacialExpressionBuildMotions.IsConstantCurve(nonZeroTangent, 30f), Is.False);

            var constantInterpolation = new AnimationCurve(
                new Keyframe(0f, 30f, float.PositiveInfinity, float.PositiveInfinity),
                new Keyframe(1f, 30f, float.PositiveInfinity, float.PositiveInfinity));
            Assert.That(FacialExpressionBuildMotions.IsConstantCurve(constantInterpolation, 30f), Is.True);
        }

        [Test]
        public void Create_WithoutDefaultSettings_ResetClipContainsOnlyShapesThatExpressionsChange()
        {
            var avatar = CreateAvatar();
            var body = AddRenderer(avatar.Root, "Body",
                ("X", 30f), ("Same", 40f), ("Mixed", 40f), ("Z", 10f), ("あ", 0f), ("vrc.v_aa", 0f), ("blink", 0f));
            var hair = AddRenderer(avatar.Root, "Hair", ("H", 20f), ("vrc.v_aa", 0f), ("あ", 0f));
            var descriptor = avatar.Root.AddComponent<VRCAvatarDescriptor>();
            descriptor.lipSync = VRC.SDKBase.VRC_AvatarDescriptor.LipSyncStyle.VisemeBlendShape;
            descriptor.VisemeSkinnedMesh = body;
            descriptor.VisemeBlendShapes = new[] { "vrc.v_aa" };
            descriptor.enableEyeLook = true;
            var eyeLookSettings = descriptor.customEyeLookSettings;
            eyeLookSettings.eyelidType = VRCAvatarDescriptor.EyelidType.Blendshapes;
            eyeLookSettings.eyelidsSkinnedMesh = body;
            eyeLookSettings.eyelidsBlendshapes = new[] { body.sharedMesh.GetBlendShapeIndex("blink") };
            descriptor.customEyeLookSettings = eyeLookSettings;

            var expression1 = CreateClip("Expression 1",
                ("Body", "X", Constant(100f)),
                ("Body", "Same", Constant(40f)),
                ("Body", "Mixed", Constant(40f)),
                ("Body", "あ", Constant(100f)),
                ("Body", "vrc.v_aa", Constant(100f)),
                ("Body", "blink", Constant(100f)),
                ("Missing/Path", "X", Constant(100f)),
                ("Body", "NoSuchShape", Constant(100f)),
                ("Hair", "H", Constant(0f)),
                ("Hair", "vrc.v_aa", Constant(100f)),
                ("Hair", "あ", Constant(100f)));
            expression1.SetCurve("Body", typeof(Transform), "localPosition.x", Constant(1f));

            var expression2 = CreateClip("Expression 2",
                ("Body", "Z", AnimationCurve.Linear(0f, 10f, 1f, 50f)),
                ("Body", "Mixed", Constant(80f)));

            var preset = CreateTemporary<FacialExpressionGesturePreset>();
            preset.fist = new FacialExpression { motion = expression2 };
            avatar.Fec.facialExpressionGesturePresets = new List<FacialExpressionGesturePreset> { preset };
            SetGroupExpressions(avatar.Fec, expression1);

            var defaultMotion = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec).DefaultMotion;
            Track(defaultMotion);

            var clip = defaultMotion as AnimationClip;
            Assert.That(clip, Is.Not.Null);
            Assert.That(GetBlendShapeValues(clip), Is.EquivalentTo(new Dictionary<string, float>
            {
                { "Body:X", 30f },
                { "Body:Mixed", 40f },
                { "Body:Z", 10f },
                { "Hair:H", 20f },
                { "Hair:vrc.v_aa", 0f },
            }));
            Assert.That(AnimationUtility.GetCurveBindings(clip).All(FacialExpressionBuildMotions.IsBlendShapeBinding), Is.True);

            foreach (var binding in AnimationUtility.GetCurveBindings(clip))
            {
                var keys = AnimationUtility.GetEditorCurve(clip, binding).keys;
                Assert.That(keys.Length, Is.EqualTo(1), binding.propertyName);
                Assert.That(keys[0].time, Is.EqualTo(0f), binding.propertyName);
            }
        }

#if FEC_VRCSDK_3_10_6_OR_NEWER
        [Test]
        public void Create_VisemeBlendShapeFaceTracking_ResetClipSkipsVisemeShapesOnlyOnFaceTrackingMeshes()
        {
            var avatar = CreateAvatar();
            var face = AddRenderer(avatar.Root, "Face", ("X", 30f), ("vrc.v_aa", 0f), ("vrc.v_oh", 0f));
            var teeth = AddRenderer(avatar.Root, "Teeth", ("vrc.v_aa", 0f));
            var hair = AddRenderer(avatar.Root, "Hair", ("vrc.v_aa", 0f));
            var descriptor = avatar.Root.AddComponent<VRCAvatarDescriptor>();
            descriptor.lipSync = VRC.SDKBase.VRC_AvatarDescriptor.LipSyncStyle.VisemeBlendShapeFaceTracking;
            descriptor.VisemeSkinnedMesh = hair;
            descriptor.faceTrackingMeshes = new List<SkinnedMeshRenderer> { face, teeth };
            descriptor.faceTrackingBlendshapesSetList = new List<VRCAvatarDescriptor.FaceTrackingBlendshapesSet>
            {
                VisemeSet("vrc.v_aa"),
                VisemeSet("vrc.v_oh"),
            };
            SetGroupExpressions(avatar.Fec, CreateClip("Expression",
                ("Face", "X", Constant(100f)),
                ("Face", "vrc.v_aa", Constant(100f)),
                ("Face", "vrc.v_oh", Constant(100f)),
                ("Teeth", "vrc.v_aa", Constant(100f)),
                ("Hair", "vrc.v_aa", Constant(100f))));

            var defaultMotion = Track(FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec).DefaultMotion);

            Assert.That(GetBlendShapeValues((AnimationClip)defaultMotion), Is.EquivalentTo(new Dictionary<string, float>
            {
                { "Face:X", 30f },
                { "Hair:vrc.v_aa", 0f },
            }));
        }

        [Test]
        public void Create_VisemeBlendShape_IgnoresFaceTrackingMeshesAndVisemeSets()
        {
            var avatar = CreateAvatar();
            var body = AddRenderer(avatar.Root, "Body", ("vrc.v_aa", 0f), ("vrc.v_oh", 0f));
            var teeth = AddRenderer(avatar.Root, "Teeth", ("vrc.v_aa", 0f));
            var descriptor = avatar.Root.AddComponent<VRCAvatarDescriptor>();
            descriptor.lipSync = VRC.SDKBase.VRC_AvatarDescriptor.LipSyncStyle.VisemeBlendShape;
            descriptor.VisemeSkinnedMesh = body;
            descriptor.VisemeBlendShapes = new[] { "vrc.v_aa" };
            descriptor.faceTrackingMeshes = new List<SkinnedMeshRenderer> { body, teeth };
            descriptor.faceTrackingBlendshapesSetList = new List<VRCAvatarDescriptor.FaceTrackingBlendshapesSet> { VisemeSet("vrc.v_oh") };
            SetGroupExpressions(avatar.Fec, CreateClip("Expression",
                ("Body", "vrc.v_aa", Constant(100f)),
                ("Body", "vrc.v_oh", Constant(100f)),
                ("Teeth", "vrc.v_aa", Constant(100f))));

            var defaultMotion = Track(FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec).DefaultMotion);

            Assert.That(GetBlendShapeValues((AnimationClip)defaultMotion), Is.EquivalentTo(new Dictionary<string, float>
            {
                { "Body:vrc.v_oh", 0f },
                { "Teeth:vrc.v_aa", 0f },
            }));
        }

        private static VRCAvatarDescriptor.FaceTrackingBlendshapesSet VisemeSet(params string[] visemeBlendShapeNames)
        {
            return new VRCAvatarDescriptor.FaceTrackingBlendshapesSet { visemeBlendshapeNames = visemeBlendShapeNames };
        }
#endif

        [Test]
        public void Create_WithoutDefaultSettingsAndResetTargets_ReturnsNullDefaultMotion()
        {
            var avatar = CreateAvatar();
            AddRenderer(avatar.Root, "Body", ("X", 30f), ("Y", 0f));
            SetGroupExpressions(avatar.Fec,
                CreateClip("Same As Scene", ("Body", "X", Constant(30f)), ("Body", "Y", Constant(0f))),
                null);

            var buildMotions = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec);

            Assert.That(buildMotions.DefaultMotion, Is.Null);
        }

        [Test]
        public void Create_UserDefaultClip_KeepsExistingCurvesAndAddsMissingShapesToCopy()
        {
            var avatar = CreateAvatar();
            AddRenderer(avatar.Root, "Body", ("X", 30f), ("Y", 0f));
            var userDefault = CreateClip("User Default", ("Body", "X", Constant(50f)));
            avatar.Fec.defaultFacialExpressionMotion = userDefault;
            SetGroupExpressions(avatar.Fec,
                CreateClip("A", ("Body", "X", Constant(100f))),
                CreateClip("B", ("Body", "Y", Constant(100f))));

            var defaultMotion = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec).DefaultMotion;
            Track(defaultMotion);

            Assert.That(defaultMotion, Is.Not.SameAs(userDefault));
            Assert.That(defaultMotion.name, Is.EqualTo("User Default"));
            Assert.That(GetBlendShapeValues((AnimationClip)defaultMotion), Is.EquivalentTo(new Dictionary<string, float>
            {
                { "Body:X", 50f },
                { "Body:Y", 0f },
            }));
            Assert.That(GetBlendShapeValues(userDefault), Is.EquivalentTo(new Dictionary<string, float>
            {
                { "Body:X", 50f },
            }));
        }

        [Test]
        public void Create_UserDefaultClipWithoutMissingShapes_ReturnsOriginalReference()
        {
            var avatar = CreateAvatar();
            AddRenderer(avatar.Root, "Body", ("X", 30f), ("Y", 0f));
            var userDefault = CreateClip("User Default", ("Body", "X", Constant(50f)), ("Body", "Y", Constant(0f)));
            avatar.Fec.defaultFacialExpressionMotion = userDefault;
            SetGroupExpressions(avatar.Fec, CreateClip("A", ("Body", "X", Constant(100f)), ("Body", "Y", Constant(100f))));

            var defaultMotion = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec).DefaultMotion;

            Assert.That(defaultMotion, Is.SameAs(userDefault));
        }

        [Test]
        public void Create_UserDefaultMotionWithoutResetTargets_ReturnsOriginalReference()
        {
            var avatar = CreateAvatar();
            AddRenderer(avatar.Root, "Body", ("X", 30f));
            var userDefault = CreateClip("User Default", ("Body", "X", Constant(50f)));
            avatar.Fec.defaultFacialExpressionMotion = userDefault;

            var defaultMotion = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec).DefaultMotion;

            Assert.That(defaultMotion, Is.SameAs(userDefault));
        }

        [Test]
        public void Create_AutoGenerated_AddsShapesOfOtherMeshes()
        {
            var avatar = CreateAvatar();
            AddRenderer(avatar.Root, "Body", ("X", 30f), ("Y", 0f));
            AddRenderer(avatar.Root, "Hair", ("H", 20f), ("Untouched", 10f));
            avatar.Root.AddComponent<VRCAvatarDescriptor>();
            avatar.Fec.generateDefaultFacialExpressionAnimation = true;
            SetGroupExpressions(avatar.Fec, CreateClip("A", ("Body", "X", Constant(100f)), ("Hair", "H", Constant(100f))));

            var defaultMotion = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec).DefaultMotion;
            Track(defaultMotion);

            Assert.That(defaultMotion, Is.InstanceOf<AnimationClip>());
            Assert.That(defaultMotion.name, Is.EqualTo("Default Facial Expression (Auto Generated)"));
            Assert.That(GetBlendShapeValues((AnimationClip)defaultMotion), Is.EquivalentTo(new Dictionary<string, float>
            {
                { "Body:X", 30f },
                { "Body:Y", 0f },
                { "Hair:H", 20f },
            }));
        }

        [Test]
        public void Create_AutoGenerationFailsWithoutAvatarDescriptor_WarnsAndUsesResetOnlyClip()
        {
            var avatar = CreateAvatar();
            AddRenderer(avatar.Root, "Body", ("X", 30f));
            avatar.Fec.generateDefaultFacialExpressionAnimation = true;
            avatar.Fec.defaultFacialExpressionMotion = CreateClip("Ignored User Default", ("Body", "X", Constant(50f)));
            SetGroupExpressions(avatar.Fec, CreateClip("A", ("Body", "X", Constant(100f))));

            LogAssert.Expect(LogType.Warning, "[FacialExpressionController] Failed to auto-generate the default facial expression animation. Continuing without a default facial expression: blend shapes that facial expressions change are reset to their values in the scene instead.");
            var defaultMotion = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec).DefaultMotion;
            Track(defaultMotion);

            Assert.That(defaultMotion.name, Is.EqualTo("Default Facial Expression (Reset)"));
            Assert.That(GetBlendShapeValues((AnimationClip)defaultMotion), Is.EquivalentTo(new Dictionary<string, float>
            {
                { "Body:X", 30f },
            }));
        }

        [Test]
        public void Create_BlendTreeDefaultMotion_SupplementsEachLeafClipAndKeepsTreeSettings()
        {
            var avatar = CreateAvatar();
            AddRenderer(avatar.Root, "Body", ("X", 30f), ("Y", 0f));
            var leafWithX = CreateClip("Leaf With X", ("Body", "X", Constant(50f)));
            var emptyLeaf = CreateClip("Empty Leaf");
            var completeLeaf = CreateClip("Complete Leaf", ("Body", "X", Constant(60f)), ("Body", "Y", Constant(10f)));
            var tree = CreateTemporary(new BlendTree
            {
                name = "User Default Tree",
                blendType = BlendTreeType.Simple1D,
                blendParameter = "FecTestBlend",
                useAutomaticThresholds = false,
            });
            tree.AddChild(leafWithX, 0f);
            tree.AddChild(emptyLeaf, 0.5f);
            tree.AddChild(leafWithX, 0.75f);
            tree.AddChild(completeLeaf, 1f);
            avatar.Fec.defaultFacialExpressionMotion = tree;
            SetGroupExpressions(avatar.Fec, CreateClip("A", ("Body", "X", Constant(100f)), ("Body", "Y", Constant(100f))));

            var defaultMotion = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec).DefaultMotion;
            var resultTree = defaultMotion as BlendTree;
            Track(resultTree);

            Assert.That(resultTree, Is.Not.Null);
            Assert.That(resultTree, Is.Not.SameAs(tree));
            Assert.That(resultTree.name, Is.EqualTo(tree.name));
            Assert.That(resultTree.blendType, Is.EqualTo(BlendTreeType.Simple1D));
            Assert.That(resultTree.blendParameter, Is.EqualTo("FecTestBlend"));
            Assert.That(resultTree.children.Select(child => child.threshold), Is.EqualTo(new[] { 0f, 0.5f, 0.75f, 1f }));

            var children = resultTree.children.Select(child => (AnimationClip)child.motion).ToArray();
            Track(children);

            Assert.That(children[0], Is.Not.SameAs(leafWithX));
            Assert.That(children[0].name, Is.EqualTo(leafWithX.name));
            Assert.That(children[2], Is.SameAs(children[0]), "The same source clip should be processed only once.");
            Assert.That(children[3], Is.SameAs(completeLeaf), "A leaf that needs no change should keep the original reference.");

            Assert.That(GetBlendShapeValues(children[0]), Is.EquivalentTo(new Dictionary<string, float> { { "Body:X", 50f }, { "Body:Y", 0f } }));
            Assert.That(GetBlendShapeValues(children[1]), Is.EquivalentTo(new Dictionary<string, float> { { "Body:X", 30f }, { "Body:Y", 0f } }));
            Assert.That(GetBlendShapeValues(children[3]), Is.EquivalentTo(new Dictionary<string, float> { { "Body:X", 60f }, { "Body:Y", 10f } }));

            Assert.That(tree.children.Select(child => child.motion), Is.EqualTo(new Motion[] { leafWithX, emptyLeaf, leafWithX, completeLeaf }));
            Assert.That(GetBlendShapeValues(emptyLeaf), Is.Empty);
        }

        [Test]
        public void Create_DirectBlendTreeDefaultMotion_WarnsAndKeepsOriginal()
        {
            var avatar = CreateAvatar();
            AddRenderer(avatar.Root, "Body", ("X", 30f));
            var tree = CreateTemporary(new BlendTree
            {
                name = "User Default Direct Tree",
                blendType = BlendTreeType.Direct,
            });
            tree.AddChild(CreateClip("Leaf"));
            avatar.Fec.defaultFacialExpressionMotion = tree;
            SetGroupExpressions(avatar.Fec, CreateClip("A", ("Body", "X", Constant(100f))));

            LogAssert.Expect(LogType.Warning, "[FacialExpressionController] The default facial expression motion contains a Direct BlendTree, so reset curves were not added to it. If blend shape values remain after a facial expression ends, use an AnimationClip or a non-Direct BlendTree instead: User Default Direct Tree");
            var defaultMotion = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec).DefaultMotion;

            Assert.That(defaultMotion, Is.SameAs(tree));
        }

        [TestCase("Empty")]
        [TestCase("NullChildren")]
        [TestCase("NestedEmpty")]
        public void Create_ClipLessDefaultMotion_UsesResetOnlyClip(string kind)
        {
            var avatar = CreateAvatar();
            AddRenderer(avatar.Root, "Body", ("X", 30f), ("Y", 0f));
            var tree = CreateClipLessTree(kind);
            avatar.Fec.defaultFacialExpressionMotion = tree;
            SetGroupExpressions(avatar.Fec, CreateClip("A", ("Body", "X", Constant(100f))));

            var defaultMotion = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec).DefaultMotion;
            Track(defaultMotion);

            Assert.That(defaultMotion, Is.InstanceOf<AnimationClip>());
            Assert.That(defaultMotion.name, Is.EqualTo("Default Facial Expression (Reset)"));
            Assert.That(GetBlendShapeValues((AnimationClip)defaultMotion), Is.EquivalentTo(new Dictionary<string, float>
            {
                { "Body:X", 30f },
            }));
        }

        [TestCase("Empty")]
        [TestCase("NullChildren")]
        [TestCase("NestedEmpty")]
        public void Create_ClipLessDefaultMotionWithoutResetTargets_ReturnsNullDefaultMotion(string kind)
        {
            var avatar = CreateAvatar();
            AddRenderer(avatar.Root, "Body", ("X", 30f));
            avatar.Fec.defaultFacialExpressionMotion = CreateClipLessTree(kind);

            Assert.That(FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec).DefaultMotion, Is.Null);
        }

        [TestCase(0.1f, 1f, 0.2f)]
        [TestCase(0.1f, 0.1f, 1f)]
        [TestCase(0.5f, 2f, 0.3f)]
        [TestCase(-1f, 1f, 0.1f)]
        public void DefaultLayer_ReleasingState_LeavesAfterReleaseDelay(float transitionDuration, float clipLength, float expectedExitTime)
        {
            var avatar = CreateAvatar();
            avatar.Fec.transitionDuration = transitionDuration;
            var userDefault = CreateClip("User Default", ("Body", "X", AnimationCurve.Constant(0f, clipLength, 30f)));

            var layer = BuildDefaultLayer(avatar.Fec, userDefault);
            var states = layer.stateMachine.states.Select(child => child.state).ToDictionary(state => state.name);

            Assert.That(states.Keys, Is.EquivalentTo(new[] { "Initial State", "Default Face Inactive", "Default Face Active", "Default Face Releasing" }));
            Assert.That(states.Values.All(state => !state.writeDefaultValues), Is.True);

            var active = states["Default Face Active"];
            var releasing = states["Default Face Releasing"];
            var inactive = states["Default Face Inactive"];
            Assert.That(active.motion, Is.SameAs(userDefault));
            Assert.That(releasing.speed, Is.EqualTo(1f));

            var activeTransitions = active.transitions;
            Assert.That(activeTransitions.Select(transition => transition.destinationState), Is.EqualTo(new[] { releasing }));
            AssertModeCondition(activeTransitions[0], AnimatorConditionMode.Equals);
            Assert.That(activeTransitions[0].hasExitTime, Is.False);
            Assert.That(activeTransitions[0].duration, Is.EqualTo(0f));

            var releasingTransitions = releasing.transitions;
            Assert.That(releasingTransitions.Select(transition => transition.destinationState), Is.EqualTo(new[] { active, inactive }));
            AssertModeCondition(releasingTransitions[0], AnimatorConditionMode.NotEqual);
            Assert.That(releasingTransitions[0].hasExitTime, Is.False);

            var toInactive = releasingTransitions[1];
            Assert.That(toInactive.conditions, Is.Empty);
            Assert.That(toInactive.hasExitTime, Is.True);
            Assert.That(toInactive.exitTime, Is.EqualTo(expectedExitTime).Within(1e-5f));
            Assert.That(toInactive.hasFixedDuration, Is.True);
            Assert.That(toInactive.duration, Is.EqualTo(0f));

            var releasingClip = releasing.motion as AnimationClip;
            Track(releasingClip);
            Assert.That(releasingClip, Is.Not.Null);
            Assert.That(releasingClip, Is.Not.SameAs(userDefault));
            Assert.That(releasingClip.name, Is.EqualTo(userDefault.name));
            Assert.That(GetBlendShapeValues(releasingClip), Is.EquivalentTo(GetBlendShapeValues(userDefault)));

            var waitCurve = AnimationUtility.GetEditorCurve(releasingClip, EditorCurveBinding.FloatCurve(WaitClipTargetPath, typeof(Transform), "m_LocalPosition.x"));
            Assert.That(waitCurve, Is.Not.Null);
            Assert.That(waitCurve.keys.Select(key => key.time), Is.EqualTo(new[] { 0f, DefaultFacialExpressionLayerBuilder.GetReleaseDelay(transitionDuration) }));
            Assert.That(waitCurve.keys.Select(key => key.value), Is.EqualTo(new[] { 0f, 0f }));

            Assert.That(AnimationUtility.GetCurveBindings(userDefault).Length, Is.EqualTo(1), "The source clip should not get the wait curve.");
        }

        [Test]
        public void DefaultLayer_ReleasingMotion_AddsWaitCurveToEveryLeafOfBlendTree()
        {
            var avatar = CreateAvatar();
            var shortLeaf = CreateClip("Short Leaf", ("Body", "X", AnimationCurve.Constant(0f, 0.5f, 30f)));
            var longLeaf = CreateClip("Long Leaf", ("Body", "X", AnimationCurve.Constant(0f, 2f, 30f)));
            var tree = CreateTemporary(new BlendTree
            {
                name = "User Default Tree",
                blendType = BlendTreeType.Simple1D,
                blendParameter = "FecTestBlend",
                useAutomaticThresholds = false,
            });
            tree.AddChild(shortLeaf, 0f);
            tree.AddChild(longLeaf, 1f);

            var layer = BuildDefaultLayer(avatar.Fec, tree);
            var releasing = layer.stateMachine.states.Select(child => child.state).Single(state => state.name == "Default Face Releasing");
            var releasingTree = releasing.motion as BlendTree;
            Track(releasingTree);

            Assert.That(releasingTree, Is.Not.Null);
            Assert.That(releasingTree, Is.Not.SameAs(tree));
            Assert.That(releasingTree.name, Is.EqualTo(tree.name));
            Assert.That(releasingTree.blendParameter, Is.EqualTo("FecTestBlend"));

            var leaves = releasingTree.children.Select(child => (AnimationClip)child.motion).ToArray();
            Track(leaves);
            Assert.That(leaves.Select(leaf => leaf.name), Is.EqualTo(new[] { "Short Leaf", "Long Leaf" }));
            Assert.That(leaves.Select(leaf => leaf.length), Is.EqualTo(new[] { 0.5f, 2f }));
            foreach (var leaf in leaves)
            {
                Assert.That(AnimationUtility.GetCurveBindings(leaf).Any(binding => binding.path == WaitClipTargetPath), Is.True, leaf.name);
            }

            var toInactive = releasing.transitions.Single(transition => transition.hasExitTime);
            Assert.That(toInactive.exitTime, Is.EqualTo(0.2f / 0.5f).Within(1e-5f));
            Assert.That(tree.children.Select(child => child.motion), Is.EqualTo(new Motion[] { shortLeaf, longLeaf }));
        }

        [Test]
        public void DefaultLayer_ReleasingMotion_ScalesWaitCurveByLeafTimeScale()
        {
            var avatar = CreateAvatar();
            var fast = CreateClip("Fast", ("Body", "X", AnimationCurve.Constant(0f, 1f, 30f)));
            var slow = CreateClip("Slow", ("Body", "X", AnimationCurve.Constant(0f, 0.5f, 30f)));
            var reverse = CreateClip("Reverse", ("Body", "X", AnimationCurve.Constant(0f, 1f, 30f)));
            var zero = CreateClip("Zero", ("Body", "X", AnimationCurve.Constant(0f, 0.5f, 30f)));
            var inner = CreateClip("Inner", ("Body", "X", AnimationCurve.Constant(0f, 0.5f, 30f)));
            var shared = CreateClip("Shared", ("Body", "X", AnimationCurve.Constant(0f, 0.5f, 30f)));

            var subtree = CreateTemporary(new BlendTree
            {
                name = "Subtree",
                blendType = BlendTreeType.Simple1D,
                blendParameter = "FecTestBlend",
                useAutomaticThresholds = false,
            });
            subtree.AddChild(inner, 0f);

            var tree = CreateTemporary(new BlendTree
            {
                name = "User Default Tree",
                blendType = BlendTreeType.Simple1D,
                blendParameter = "FecTestBlend",
                useAutomaticThresholds = false,
            });
            tree.AddChild(fast, 0f);
            tree.AddChild(slow, 1f);
            tree.AddChild(reverse, 2f);
            tree.AddChild(zero, 3f);
            tree.AddChild(subtree, 4f);
            tree.AddChild(shared, 5f);
            tree.AddChild(shared, 6f);
            var children = tree.children;
            var timeScales = new[] { 4f, 0.5f, -2f, 0f, 3f, 1f, 1.5f };
            for (var i = 0; i < children.Length; i++)
            {
                children[i].timeScale = timeScales[i];
            }

            tree.children = children;
            Assert.That(tree.children[3].timeScale, Is.EqualTo(0.01f), "Unity replaces a timeScale of 0 with 0.01.");

            var layer = BuildDefaultLayer(avatar.Fec, tree);
            var releasing = layer.stateMachine.states.Select(child => child.state).Single(state => state.name == "Default Face Releasing");
            var releasingTree = releasing.motion as BlendTree;
            Track(releasingTree);
            Assert.That(releasingTree, Is.Not.Null);
            Assert.That(releasingTree.children.Select(child => child.timeScale), Is.EqualTo(tree.children.Select(child => child.timeScale)), "The timeScale of each child should be kept.");

            var releasingSubtree = releasingTree.children[4].motion as BlendTree;
            Track(releasingSubtree);
            Assert.That(releasingSubtree, Is.Not.Null);

            var leaves = releasingTree.children.Select(child => child.motion as AnimationClip).ToList();
            leaves[4] = (AnimationClip)releasingSubtree.children[0].motion;
            Track(leaves.Distinct().ToArray());
            Assert.That(leaves[6], Is.SameAs(leaves[5]), "The same source clip should be processed only once.");

            var expectedWaitLengths = new[]
            {
                ReleaseDelay * 4f,
                ReleaseDelay * 0.5f,
                ReleaseDelay * 2f,
                ReleaseDelay * 0.01f,
                ReleaseDelay * 1f,
                ReleaseDelay * 1.5f,
                ReleaseDelay * 1.5f,
            };
            for (var i = 0; i < leaves.Count; i++)
            {
                Assert.That(GetWaitCurveEndTime(leaves[i]), Is.EqualTo(expectedWaitLengths[i]).Within(1e-6f), leaves[i].name);
            }

            var toInactive = releasing.transitions.Single(transition => transition.hasExitTime);
            Assert.That(toInactive.exitTime, Is.EqualTo(ReleaseDelay / (1f / 4f)).Within(1e-5f));
        }

        [TestCase(4f, 4f)]
        [TestCase(0.5f, 0.5f)]
        [TestCase(-2f, 2f)]
        [TestCase(0f, 0.01f)]
        public void GetLeafPlaybackSpeed_UsesAbsoluteValueAndTreatsZeroAsUnityDoes(float timeScale, float expectedSpeed)
        {
            Assert.That(DefaultFacialExpressionLayerBuilder.GetLeafPlaybackSpeed(timeScale), Is.EqualTo(expectedSpeed));
        }

        [Test]
        public void DefaultLayer_ReleasingMotion_ZeroTimeScaleOnlyLeaf()
        {
            var avatar = CreateAvatar();
            var leaf = CreateClip("Zero", ("Body", "X", Constant(30f)));
            var tree = CreateTemporary(new BlendTree
            {
                name = "User Default Tree",
                blendType = BlendTreeType.Simple1D,
                blendParameter = "FecTestBlend",
                useAutomaticThresholds = false,
            });
            tree.AddChild(leaf, 0f);
            var children = tree.children;
            children[0].timeScale = 0f;
            tree.children = children;
            Assert.That(tree.children[0].timeScale, Is.EqualTo(0.01f), "Unity replaces a timeScale of 0 with 0.01.");

            var layer = BuildDefaultLayer(avatar.Fec, tree);
            var releasing = layer.stateMachine.states.Select(child => child.state).Single(state => state.name == "Default Face Releasing");
            var releasingTree = (BlendTree)releasing.motion;
            Track(releasingTree);
            var releasingLeaf = (AnimationClip)releasingTree.children[0].motion;
            Track(releasingLeaf);

            Assert.That(releasingTree.children[0].timeScale, Is.EqualTo(0.01f));
            Assert.That(leaf.length, Is.EqualTo(1f));
            Assert.That(GetWaitCurveEndTime(releasingLeaf), Is.EqualTo(ReleaseDelay * 0.01f).Within(1e-6f));

            var toInactive = releasing.transitions.Single(transition => transition.hasExitTime);
            Assert.That(toInactive.exitTime, Is.EqualTo(ReleaseDelay / (1f / 0.01f)).Within(1e-6f));
        }

        [Test]
        public void Build_UserDefaultMotionAssets_AreNotModified()
        {
            var folderPath = CreateTemporaryAssetFolder();
            var clipAsset = SaveAsset(CreateClip("User Default Clip", ("Body", "X", Constant(50f))), $"{folderPath}/UserDefaultClip.anim");
            var leafAsset = SaveAsset(CreateClip("User Default Leaf", ("Body", "X", AnimationCurve.Linear(0f, 40f, 1f, 50f))), $"{folderPath}/UserDefaultLeaf.anim");
            var treeAsset = new BlendTree
            {
                name = "User Default Tree",
                blendType = BlendTreeType.Simple1D,
                blendParameter = "FecTestBlend",
                useAutomaticThresholds = false,
            };
            treeAsset.AddChild(leafAsset, 0f);
            treeAsset = SaveAsset(treeAsset, $"{folderPath}/UserDefaultTree.asset");

            foreach (var userDefault in new Motion[] { clipAsset, treeAsset })
            {
                var avatar = CreateAvatar();
                AddRenderer(avatar.Root, "Body", ("X", 30f), ("Y", 0f));
                avatar.Fec.defaultFacialExpressionMotion = userDefault;
                SetGroupExpressions(avatar.Fec, CreateClip("A", ("Body", "X", Constant(100f)), ("Body", "Y", Constant(100f))));

                var before = SnapshotMotion(userDefault);

                var defaultMotion = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec).DefaultMotion;
                Assert.That(defaultMotion, Is.Not.SameAs(userDefault), "The test needs a motion that gets reset curves.");
                Track(defaultMotion);
                var layer = BuildDefaultLayer(avatar.Fec, defaultMotion);
                Track(layer.stateMachine.states.Select(child => child.state.motion).ToArray());

                Assert.That(SnapshotMotion(userDefault), Is.EqualTo(before), userDefault.name);
                Assert.That(EditorUtility.IsDirty(userDefault), Is.False, userDefault.name);
            }

            Assert.That(EditorUtility.IsDirty(leafAsset), Is.False);
        }

        [Test]
        public void ZeroCurveRemoval_RemovesOnlyCurvesThatStayAtZero()
        {
            var avatar = CreateAvatar();
            avatar.Fec.removeZeroBlendShapeCurves = true;
            var clip = CreateClip("Expression",
                ("Body", "SingleKey", new AnimationCurve(new Keyframe(0f, 0f, 5f, 5f))),
                ("Body", "SingleKeyWithinTolerance", new AnimationCurve(new Keyframe(0f, 0.00005f))),
                ("Body", "SingleKeyOutsideTolerance", new AnimationCurve(new Keyframe(0f, 0.001f))),
                ("Body", "MultipleKeys", Constant(0f)),
                ("Body", "MultipleKeysWithinTolerance", new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(1f, 0.00005f))),
                ("Body", "MultipleKeysOutsideTolerance", new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(1f, 0.001f))),
                ("Body", "NonZeroTangent", new AnimationCurve(new Keyframe(0f, 0f, 0f, 1f), new Keyframe(1f, 0f))),
                ("Body", "ConstantInterpolation", new AnimationCurve(
                    new Keyframe(0f, 0f, float.PositiveInfinity, float.PositiveInfinity),
                    new Keyframe(1f, 0f, float.PositiveInfinity, float.PositiveInfinity))));
            var expression = Expression(clip);
            SetGroupFacialExpressions(avatar.Fec, expression);

            var motion = Track(FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec).GetExpressionMotion(expression));

            Assert.That(motion, Is.Not.SameAs(clip));
            Assert.That(motion.name, Is.EqualTo(clip.name));
            Assert.That(GetBlendShapeValues((AnimationClip)motion).Keys, Is.EquivalentTo(new[]
            {
                "Body:SingleKeyOutsideTolerance",
                "Body:MultipleKeysOutsideTolerance",
                "Body:NonZeroTangent",
            }));
        }

        [Test]
        public void ZeroCurveRemoval_KeepsCurvesFromZeroAndCurvesOtherThanBlendShapes()
        {
            var avatar = CreateAvatar();
            avatar.Fec.removeZeroBlendShapeCurves = true;
            var fromZero = AnimationCurve.Linear(0f, 0f, 1f, 100f);
            var clip = CreateClip("Expression", ("Body", "Zero", Constant(0f)), ("Body", "FromZero", fromZero));
            clip.SetCurve("Body", typeof(Transform), "localPosition.x", Constant(0f));
            clip.SetCurve("Body", typeof(SkinnedMeshRenderer), "material._Color.r", Constant(0f));
            clip.SetCurve("Body", typeof(GameObject), "m_IsActive", Constant(0f));
            var expression = Expression(clip);
            SetGroupFacialExpressions(avatar.Fec, expression);

            var motion = (AnimationClip)Track(FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec).GetExpressionMotion(expression));

            var resultCurveKeys = GetCurveKeys(motion);
            Assert.That(resultCurveKeys, Is.EquivalentTo(GetCurveKeys(clip).Where(key => key != "Body|SkinnedMeshRenderer|blendShape.Zero")));
            Assert.That(resultCurveKeys, Does.Contain("Body|SkinnedMeshRenderer|material._Color.r"));
            Assert.That(resultCurveKeys, Does.Contain("Body|GameObject|m_IsActive"));
            Assert.That(resultCurveKeys, Has.Some.StartsWith("Body|Transform|"));
            Assert.That(resultCurveKeys, Does.Not.Contain("Body|SkinnedMeshRenderer|blendShape.Zero"));
            var fromZeroBinding = EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer), "blendShape.FromZero");
            Assert.That(
                AnimationUtility.GetEditorCurve(motion, fromZeroBinding).keys.Select(key => (key.time, key.value)),
                Is.EqualTo(fromZero.keys.Select(key => (key.time, key.value))));
        }

        [TestCase(false, ZeroCurveRemovalMode.UseControllerSetting, false)]
        [TestCase(false, ZeroCurveRemovalMode.Remove, true)]
        [TestCase(false, ZeroCurveRemovalMode.Keep, false)]
        [TestCase(true, ZeroCurveRemovalMode.UseControllerSetting, true)]
        [TestCase(true, ZeroCurveRemovalMode.Remove, true)]
        [TestCase(true, ZeroCurveRemovalMode.Keep, false)]
        public void ZeroCurveRemoval_FollowsControllerSettingUnlessExpressionOverridesIt(bool removeZeroBlendShapeCurves, ZeroCurveRemovalMode mode, bool expectedRemoved)
        {
            var avatar = CreateAvatar();
            avatar.Fec.removeZeroBlendShapeCurves = removeZeroBlendShapeCurves;
            var clip = CreateClip("Expression", ("Body", "Zero", Constant(0f)), ("Body", "NonZero", Constant(100f)));
            var expression = Expression(clip, mode);
            SetGroupFacialExpressions(avatar.Fec, expression);

            var motion = Track(FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec).GetExpressionMotion(expression));

            var expectedShapes = expectedRemoved ? new[] { "Body:NonZero" } : new[] { "Body:Zero", "Body:NonZero" };
            Assert.That(ReferenceEquals(motion, clip), Is.EqualTo(!expectedRemoved));
            Assert.That(GetBlendShapeValues((AnimationClip)motion).Keys, Is.EquivalentTo(expectedShapes));
        }

        [TestCase(false, ZeroCurveRemovalMode.UseControllerSetting, false)]
        [TestCase(false, ZeroCurveRemovalMode.Remove, true)]
        [TestCase(false, ZeroCurveRemovalMode.Keep, false)]
        [TestCase(true, ZeroCurveRemovalMode.UseControllerSetting, true)]
        [TestCase(true, ZeroCurveRemovalMode.Remove, true)]
        [TestCase(true, ZeroCurveRemovalMode.Keep, false)]
        public void ZeroCurveRemoval_UserDefaultMotion_FollowsControllerSettingUnlessOverridden(bool removeZeroBlendShapeCurves, ZeroCurveRemovalMode mode, bool expectedRemoved)
        {
            var avatar = CreateAvatar();
            avatar.Fec.removeZeroBlendShapeCurves = removeZeroBlendShapeCurves;
            avatar.Fec.defaultMotionZeroCurveRemoval = mode;
            var userDefault = CreateClip("User Default", ("Body", "Zero", Constant(0f)), ("Body", "NonZero", Constant(50f)));
            avatar.Fec.defaultFacialExpressionMotion = userDefault;

            var defaultMotion = Track(FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec).DefaultMotion);

            var expectedShapes = expectedRemoved ? new[] { "Body:NonZero" } : new[] { "Body:Zero", "Body:NonZero" };
            Assert.That(ReferenceEquals(defaultMotion, userDefault), Is.EqualTo(!expectedRemoved));
            Assert.That(defaultMotion.name, Is.EqualTo(userDefault.name));
            Assert.That(GetBlendShapeValues((AnimationClip)defaultMotion).Keys, Is.EquivalentTo(expectedShapes));
        }

        [Test]
        public void ZeroCurveRemoval_SharedMotion_EachExpressionGetsItsOwnResult()
        {
            var avatar = CreateAvatar();
            var shared = CreateClip("Shared", ("Body", "Zero", Constant(0f)), ("Body", "NonZero", Constant(100f)));
            var removed = Expression(shared, ZeroCurveRemovalMode.Remove);
            var kept = Expression(shared, ZeroCurveRemovalMode.Keep);
            var removedAgain = Expression(shared, ZeroCurveRemovalMode.Remove);
            var preset = CreateTemporary<FacialExpressionGesturePreset>();
            preset.fist = Expression(shared);
            avatar.Fec.facialExpressionGesturePresets = new List<FacialExpressionGesturePreset> { preset };
            SetGroupFacialExpressions(avatar.Fec, removed, kept, removedAgain);

            var buildMotions = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec);
            var removedMotion = Track(buildMotions.GetExpressionMotion(removed));

            Assert.That(removedMotion, Is.Not.SameAs(shared));
            Assert.That(removedMotion.name, Is.EqualTo(shared.name));
            Assert.That(GetBlendShapeValues((AnimationClip)removedMotion).Keys, Is.EquivalentTo(new[] { "Body:NonZero" }));
            Assert.That(buildMotions.GetExpressionMotion(removedAgain), Is.SameAs(removedMotion), "The same source motion should be processed only once.");
            Assert.That(buildMotions.GetExpressionMotion(kept), Is.SameAs(shared));
            Assert.That(buildMotions.GetExpressionMotion(preset.fist), Is.SameAs(shared));
            Assert.That(GetBlendShapeValues(shared).Keys, Is.EquivalentTo(new[] { "Body:Zero", "Body:NonZero" }));
        }

        [Test]
        public void ZeroCurveRemoval_KeepsZeroCurvesOfShapesThatUserDefaultMotionSetsToNonZero()
        {
            var avatar = CreateAvatar();
            avatar.Fec.removeZeroBlendShapeCurves = true;
            avatar.Fec.defaultMotionZeroCurveRemoval = ZeroCurveRemovalMode.Keep;
            avatar.Fec.defaultFacialExpressionMotion = CreateClip("User Default",
                ("Body", "NonZeroInDefault", Constant(50f)),
                ("Body", "ZeroInDefault", Constant(0f)),
                ("Hair", "NonZeroInOtherRenderer", Constant(50f)));
            var expression = Expression(CreateClip("Expression",
                ("Body", "NonZeroInDefault", Constant(0f)),
                ("Body", "ZeroInDefault", Constant(0f)),
                ("Body", "NotInDefault", Constant(0f)),
                ("Body", "NonZeroInOtherRenderer", Constant(0f)),
                ("Body", "Smile", Constant(100f))));
            SetGroupFacialExpressions(avatar.Fec, expression);

            var motion = (AnimationClip)Track(FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec).GetExpressionMotion(expression));

            Assert.That(GetBlendShapeValues(motion), Is.EquivalentTo(new Dictionary<string, float>
            {
                { "Body:NonZeroInDefault", 0f },
                { "Body:Smile", 100f },
            }));
        }

        [Test]
        public void ZeroCurveRemoval_AutoGeneratedDefault_IsNotRemovedAndGivesNoException()
        {
            var avatar = CreateAvatar();
            AddRenderer(avatar.Root, "Body", ("X", 30f), ("Y", 0f));
            avatar.Root.AddComponent<VRCAvatarDescriptor>();
            avatar.Fec.generateDefaultFacialExpressionAnimation = true;
            avatar.Fec.removeZeroBlendShapeCurves = true;
            avatar.Fec.defaultMotionZeroCurveRemoval = ZeroCurveRemovalMode.Remove;
            avatar.Fec.defaultFacialExpressionMotion = CreateClip("Ignored User Default", ("Body", "X", Constant(50f)));
            var expression = Expression(CreateClip("Expression", ("Body", "X", Constant(0f)), ("Body", "Y", Constant(100f))));
            SetGroupFacialExpressions(avatar.Fec, expression);

            var buildMotions = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec);
            var motion = (AnimationClip)Track(buildMotions.GetExpressionMotion(expression));
            var defaultMotion = (AnimationClip)Track(buildMotions.DefaultMotion);

            Assert.That(GetBlendShapeValues(motion), Is.EquivalentTo(new Dictionary<string, float> { { "Body:Y", 100f } }));
            Assert.That(defaultMotion.name, Is.EqualTo("Default Facial Expression (Auto Generated)"));
            Assert.That(GetBlendShapeValues(defaultMotion), Is.EquivalentTo(new Dictionary<string, float>
            {
                { "Body:X", 30f },
                { "Body:Y", 0f },
            }));
        }

        [Test]
        public void ZeroCurveRemoval_BlendTree_RemovesFromEveryClipAndKeepsTreeSettings()
        {
            var avatar = CreateAvatar();
            avatar.Fec.removeZeroBlendShapeCurves = true;
            var zeroLeaf = CreateClip("Zero Leaf", ("Body", "X", Constant(0f)), ("Body", "Y", Constant(100f)));
            var nestedZeroLeaf = CreateClip("Nested Zero Leaf", ("Body", "X", Constant(0f)), ("Body", "Y", Constant(50f)));
            var leafWithoutX = CreateClip("Leaf Without X", ("Body", "Y", Constant(30f)));
            var subtree = CreateTemporary(new BlendTree
            {
                name = "Expression Subtree",
                blendType = BlendTreeType.SimpleDirectional2D,
                blendParameter = "FecTestBlendX",
                blendParameterY = "FecTestBlendY",
                useAutomaticThresholds = false,
            });
            subtree.AddChild(nestedZeroLeaf, new Vector2(0f, 1f));
            subtree.AddChild(leafWithoutX, new Vector2(1f, 0f));
            var tree = CreateTemporary(new BlendTree
            {
                name = "Expression Tree",
                blendType = BlendTreeType.Simple1D,
                blendParameter = "FecTestBlend",
                useAutomaticThresholds = false,
            });
            tree.AddChild(zeroLeaf, 0f);
            tree.AddChild(subtree, 0.5f);
            tree.AddChild(leafWithoutX, 1f);
            var children = tree.children;
            children[0].timeScale = 2f;
            tree.children = children;
            var expression = Expression(tree);
            SetGroupFacialExpressions(avatar.Fec, expression);

            var resultTree = Track(FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec).GetExpressionMotion(expression) as BlendTree);

            Assert.That(resultTree, Is.Not.Null);
            Assert.That(resultTree, Is.Not.SameAs(tree));
            Assert.That(resultTree.name, Is.EqualTo(tree.name));
            Assert.That(resultTree.blendType, Is.EqualTo(BlendTreeType.Simple1D));
            Assert.That(resultTree.blendParameter, Is.EqualTo("FecTestBlend"));
            Assert.That(resultTree.useAutomaticThresholds, Is.False);
            Assert.That(resultTree.children.Select(child => child.threshold), Is.EqualTo(new[] { 0f, 0.5f, 1f }));
            Assert.That(resultTree.children.Select(child => child.timeScale), Is.EqualTo(new[] { 2f, 1f, 1f }));

            var resultSubtree = Track(resultTree.children[1].motion as BlendTree);
            Assert.That(resultSubtree, Is.Not.Null);
            Assert.That(resultSubtree, Is.Not.SameAs(subtree));
            Assert.That(resultSubtree.name, Is.EqualTo(subtree.name));
            Assert.That(resultSubtree.blendType, Is.EqualTo(BlendTreeType.SimpleDirectional2D));
            Assert.That(resultSubtree.blendParameter, Is.EqualTo("FecTestBlendX"));
            Assert.That(resultSubtree.blendParameterY, Is.EqualTo("FecTestBlendY"));
            Assert.That(resultSubtree.children.Select(child => child.position), Is.EqualTo(new[] { new Vector2(0f, 1f), new Vector2(1f, 0f) }));

            var resultZeroLeaf = (AnimationClip)Track(resultTree.children[0].motion);
            var resultNestedZeroLeaf = (AnimationClip)Track(resultSubtree.children[0].motion);
            Assert.That(resultZeroLeaf.name, Is.EqualTo(zeroLeaf.name));
            Assert.That(GetBlendShapeValues(resultZeroLeaf), Is.EquivalentTo(new Dictionary<string, float> { { "Body:Y", 100f } }));
            Assert.That(GetBlendShapeValues(resultNestedZeroLeaf), Is.EquivalentTo(new Dictionary<string, float> { { "Body:Y", 50f } }));
            Assert.That(resultTree.children[2].motion, Is.SameAs(leafWithoutX));
            Assert.That(resultSubtree.children[1].motion, Is.SameAs(leafWithoutX));

            Assert.That(tree.children.Select(child => child.motion), Is.EqualTo(new Motion[] { zeroLeaf, subtree, leafWithoutX }));
            Assert.That(subtree.children.Select(child => child.motion), Is.EqualTo(new Motion[] { nestedZeroLeaf, leafWithoutX }));
            Assert.That(GetBlendShapeValues(zeroLeaf).Keys, Is.EquivalentTo(new[] { "Body:X", "Body:Y" }));
        }

        [Test]
        public void ZeroCurveRemoval_BlendTree_KeepsShapeInEveryClipWhenAnyClipSetsItToNonZero()
        {
            var avatar = CreateAvatar();
            avatar.Fec.removeZeroBlendShapeCurves = true;
            var zeroLeaf = CreateClip("Zero Leaf", ("Body", "X", Constant(0f)), ("Body", "Y", Constant(0f)));
            var nestedNonZeroLeaf = CreateClip("Nested Non-zero Leaf", ("Body", "X", Constant(100f)));
            var subtree = Create1DTree("Expression Subtree", nestedNonZeroLeaf);
            var tree = Create1DTree("Expression Tree", zeroLeaf, subtree);
            var expression = Expression(tree);
            SetGroupFacialExpressions(avatar.Fec, expression);

            var resultTree = (BlendTree)Track(FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec).GetExpressionMotion(expression));

            Assert.That(resultTree, Is.Not.SameAs(tree), "The test needs a tree from which another shape is removed.");
            Assert.That(GetBlendShapeValues((AnimationClip)Track(resultTree.children[0].motion)), Is.EquivalentTo(new Dictionary<string, float> { { "Body:X", 0f } }));
            Assert.That(resultTree.children[1].motion, Is.SameAs(subtree));
        }

        [Test]
        public void ZeroCurveRemoval_SameClipInDifferentMotions_IsJudgedPerMotion()
        {
            var avatar = CreateAvatar();
            avatar.Fec.removeZeroBlendShapeCurves = true;
            var sharedLeaf = CreateClip("Shared Leaf", ("Body", "X", Constant(0f)), ("Body", "Y", Constant(100f)));
            var treeWithNonZeroX = Create1DTree("Tree With Non-zero X", sharedLeaf, CreateClip("Non-zero Leaf", ("Body", "X", Constant(100f))));
            var treeWithoutX = Create1DTree("Tree Without X", sharedLeaf, CreateClip("Leaf Without X", ("Body", "Y", Constant(50f))));
            var keptExpression = Expression(treeWithNonZeroX);
            var clipExpression = Expression(sharedLeaf);
            var removedExpression = Expression(treeWithoutX);
            SetGroupFacialExpressions(avatar.Fec, keptExpression, clipExpression, removedExpression);

            var buildMotions = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec);
            var clipResult = (AnimationClip)Track(buildMotions.GetExpressionMotion(clipExpression));
            var removedTreeResult = (BlendTree)Track(buildMotions.GetExpressionMotion(removedExpression));

            Assert.That(buildMotions.GetExpressionMotion(keptExpression), Is.SameAs(treeWithNonZeroX));
            Assert.That(GetBlendShapeValues(clipResult), Is.EquivalentTo(new Dictionary<string, float> { { "Body:Y", 100f } }));
            Assert.That(GetBlendShapeValues((AnimationClip)Track(removedTreeResult.children[0].motion)), Is.EquivalentTo(new Dictionary<string, float> { { "Body:Y", 100f } }));
            Assert.That(GetBlendShapeValues(sharedLeaf).Keys, Is.EquivalentTo(new[] { "Body:X", "Body:Y" }));
        }

        [Test]
        public void ZeroCurveRemoval_UserDefaultBlendTree_RemovesOnlyShapesThatAreZeroInEveryClip()
        {
            var avatar = CreateAvatar();
            avatar.Fec.removeZeroBlendShapeCurves = true;
            var zeroLeaf = CreateClip("Default Zero Leaf", ("Body", "X", Constant(0f)), ("Body", "Y", Constant(0f)));
            var nonZeroLeaf = CreateClip("Default Non-zero Leaf", ("Body", "X", Constant(100f)));
            var userDefault = Create1DTree("User Default Tree", zeroLeaf, nonZeroLeaf);
            avatar.Fec.defaultFacialExpressionMotion = userDefault;

            var defaultTree = (BlendTree)Track(FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec).DefaultMotion);

            Assert.That(defaultTree, Is.Not.SameAs(userDefault));
            Assert.That(GetBlendShapeValues((AnimationClip)Track(defaultTree.children[0].motion)), Is.EquivalentTo(new Dictionary<string, float> { { "Body:X", 0f } }));
            Assert.That(defaultTree.children[1].motion, Is.SameAs(nonZeroLeaf));
        }

        [Test]
        public void ZeroCurveRemoval_ExpressionAndDefaultShareClip_ExpressionGetsNoResetCurvesAndOwnCopy()
        {
            var avatar = CreateAvatar();
            AddRenderer(avatar.Root, "Body", ("X", 30f), ("Y", 0f), ("Z", 0f));
            avatar.Fec.removeZeroBlendShapeCurves = true;
            var shared = CreateClip("Shared", ("Body", "X", Constant(0f)), ("Body", "Y", Constant(100f)));
            avatar.Fec.defaultFacialExpressionMotion = shared;
            var sharedExpression = Expression(shared);
            SetGroupFacialExpressions(avatar.Fec, sharedExpression, Expression(CreateClip("Other", ("Body", "Z", Constant(100f)))));

            var buildMotions = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec);
            var expressionMotion = (AnimationClip)Track(buildMotions.GetExpressionMotion(sharedExpression));
            var defaultMotion = (AnimationClip)Track(buildMotions.DefaultMotion);

            Assert.That(GetBlendShapeValues(expressionMotion), Is.EquivalentTo(new Dictionary<string, float> { { "Body:Y", 100f } }));
            Assert.That(GetBlendShapeValues(defaultMotion), Is.EquivalentTo(new Dictionary<string, float>
            {
                { "Body:Y", 100f },
                { "Body:Z", 0f },
            }));
            Assert.That(expressionMotion, Is.Not.SameAs(defaultMotion));
            Assert.That(expressionMotion, Is.Not.SameAs(shared));
            Assert.That(GetBlendShapeValues(shared).Keys, Is.EquivalentTo(new[] { "Body:X", "Body:Y" }));
        }

        [Test]
        public void ZeroCurveRemoval_ExpressionWithDirectBlendTree_KeepsOriginalAndWarnsWithoutCounting()
        {
            var avatar = CreateAvatar();
            avatar.Fec.removeZeroBlendShapeCurves = true;
            var directTree = CreateDirectTree("Direct Tree",
                CreateClip("Direct Leaf 1", ("Body", "X", Constant(0f)), ("Body", "Y", Constant(100f))),
                CreateClip("Direct Leaf 2", ("Body", "X", Constant(0f)), ("Body", "Z", Constant(100f))));
            var directExpression = Expression(directTree);
            var clipExpression = Expression(CreateClip("Clip", ("Body", "X", Constant(0f)), ("Body", "Y", Constant(100f))));
            SetGroupFacialExpressions(avatar.Fec, directExpression, clipExpression);

            FacialExpressionBuildMotions buildMotions = null;
            var logs = CaptureFacialExpressionControllerLogs(() => buildMotions = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec));
            Track(buildMotions.GetExpressionMotion(clipExpression));

            Assert.That(buildMotions.GetExpressionMotion(directExpression), Is.SameAs(directTree));
            Assert.That(logs, Is.EqualTo(new[]
            {
                (LogType.Warning, "[FacialExpressionController] The motion contains a Direct BlendTree, so zero-value blend shape curves were not removed from it: Direct Tree"),
                (LogType.Log, "[FacialExpressionController] Removed zero-value blend shape curves. Curves: 1, Clips: 1."),
            }));
        }

        [Test]
        public void ZeroCurveRemoval_BlendTreeWithNestedDirectBlendTree_KeepsOriginalAndWarns()
        {
            var avatar = CreateAvatar();
            avatar.Fec.removeZeroBlendShapeCurves = true;
            var nestedDirectTree = CreateDirectTree("Nested Direct Tree", CreateClip("Direct Leaf", ("Body", "X", Constant(0f))));
            var tree = Create1DTree("Tree With Nested Direct Tree", CreateClip("Leaf", ("Body", "X", Constant(0f))), nestedDirectTree);
            var expression = Expression(tree);
            SetGroupFacialExpressions(avatar.Fec, expression);

            FacialExpressionBuildMotions buildMotions = null;
            var logs = CaptureFacialExpressionControllerLogs(() => buildMotions = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec));

            Assert.That(buildMotions.GetExpressionMotion(expression), Is.SameAs(tree));
            Assert.That(logs, Is.EqualTo(new[]
            {
                (LogType.Warning, "[FacialExpressionController] The motion contains a Direct BlendTree, so zero-value blend shape curves were not removed from it: Tree With Nested Direct Tree"),
            }));
        }

        [Test]
        public void ZeroCurveRemoval_UserDefaultDirectBlendTree_KeepsOriginalAndWarns()
        {
            var avatar = CreateAvatar();
            avatar.Fec.removeZeroBlendShapeCurves = true;
            var userDefault = CreateDirectTree("User Default Direct Tree",
                CreateClip("Default Leaf 1", ("Body", "X", Constant(0f)), ("Body", "Y", Constant(50f))),
                CreateClip("Default Leaf 2", ("Body", "X", Constant(0f)), ("Body", "Z", Constant(50f))));
            avatar.Fec.defaultFacialExpressionMotion = userDefault;

            FacialExpressionBuildMotions buildMotions = null;
            var logs = CaptureFacialExpressionControllerLogs(() => buildMotions = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec));

            Assert.That(buildMotions.DefaultMotion, Is.SameAs(userDefault));
            Assert.That(logs, Is.EqualTo(new[]
            {
                (LogType.Warning, "[FacialExpressionController] The motion contains a Direct BlendTree, so zero-value blend shape curves were not removed from it: User Default Direct Tree"),
            }));
        }

        [Test]
        public void ZeroCurveRemoval_DirectBlendTreeUsedAsDefaultAndExpression_WarnsOnce()
        {
            var avatar = CreateAvatar();
            avatar.Fec.removeZeroBlendShapeCurves = true;
            var directTree = CreateDirectTree("Shared Direct Tree", CreateClip("Direct Leaf", ("Body", "X", Constant(0f))));
            avatar.Fec.defaultFacialExpressionMotion = directTree;
            var expression = Expression(directTree);
            SetGroupFacialExpressions(avatar.Fec, expression);

            FacialExpressionBuildMotions buildMotions = null;
            var logs = CaptureFacialExpressionControllerLogs(() => buildMotions = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec));

            Assert.That(buildMotions.GetExpressionMotion(expression), Is.SameAs(directTree));
            Assert.That(buildMotions.DefaultMotion, Is.SameAs(directTree));
            Assert.That(logs, Is.EqualTo(new[]
            {
                (LogType.Warning, "[FacialExpressionController] The motion contains a Direct BlendTree, so zero-value blend shape curves were not removed from it: Shared Direct Tree"),
            }));
        }

        [Test]
        public void ZeroCurveRemoval_DirectBlendTreeWithoutRemovableCurves_DoesNotWarn()
        {
            var avatar = CreateAvatar();
            avatar.Fec.removeZeroBlendShapeCurves = true;
            var userDefault = CreateDirectTree("User Default Direct Tree", CreateClip("Default Leaf", ("Body", "Y", Constant(50f))));
            avatar.Fec.defaultFacialExpressionMotion = userDefault;
            var expressionTree = CreateDirectTree("Expression Direct Tree",
                CreateClip("Zero Leaf", ("Body", "X", Constant(0f)), ("Body", "Y", Constant(0f))),
                CreateClip("Non-zero Leaf", ("Body", "X", Constant(100f))));
            var expression = Expression(expressionTree);
            SetGroupFacialExpressions(avatar.Fec, expression);

            FacialExpressionBuildMotions buildMotions = null;
            var logs = CaptureFacialExpressionControllerLogs(() => buildMotions = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec));

            Assert.That(buildMotions.GetExpressionMotion(expression), Is.SameAs(expressionTree));
            Assert.That(buildMotions.DefaultMotion, Is.SameAs(userDefault));
            Assert.That(logs, Is.Empty);
        }

        [Test]
        public void ZeroCurveRemoval_MotionWithoutZeroCurves_KeepsOriginalReference()
        {
            var avatar = CreateAvatar();
            avatar.Fec.removeZeroBlendShapeCurves = true;
            var clip = CreateClip("Expression", ("Body", "X", Constant(100f)), ("Body", "FromZero", AnimationCurve.Linear(0f, 0f, 1f, 100f)));
            clip.SetCurve("Body", typeof(Transform), "localPosition.x", Constant(0f));
            var tree = CreateTemporary(new BlendTree
            {
                name = "Expression Tree",
                blendType = BlendTreeType.Simple1D,
                blendParameter = "FecTestBlend",
                useAutomaticThresholds = false,
            });
            tree.AddChild(clip, 0f);
            tree.AddChild(CreateClip("Leaf", ("Body", "Y", Constant(50f))), 1f);
            var clipExpression = Expression(clip);
            var treeExpression = Expression(tree);
            SetGroupFacialExpressions(avatar.Fec, clipExpression, treeExpression);

            var buildMotions = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec);

            Assert.That(buildMotions.GetExpressionMotion(clipExpression), Is.SameAs(clip));
            Assert.That(buildMotions.GetExpressionMotion(treeExpression), Is.SameAs(tree));
        }

        [Test]
        public void ZeroCurveRemoval_SourceAssets_AreNotModified()
        {
            var folderPath = CreateTemporaryAssetFolder();
            var expressionClip = SaveAsset(CreateClip("Expression Clip", ("Body", "X", Constant(0f)), ("Body", "Z", Constant(100f))), $"{folderPath}/ExpressionClip.anim");
            var leaf = SaveAsset(CreateClip("Expression Leaf", ("Body", "X", Constant(0f)), ("Body", "Z", Constant(50f))), $"{folderPath}/ExpressionLeaf.anim");
            var tree = new BlendTree
            {
                name = "Expression Tree",
                blendType = BlendTreeType.Simple1D,
                blendParameter = "FecTestBlend",
                useAutomaticThresholds = false,
            };
            tree.AddChild(leaf, 0f);
            tree = SaveAsset(tree, $"{folderPath}/ExpressionTree.asset");
            var userDefault = SaveAsset(CreateClip("User Default", ("Body", "X", Constant(0f)), ("Body", "Y", Constant(50f))), $"{folderPath}/UserDefault.anim");
            var sources = new Motion[] { expressionClip, leaf, tree, userDefault };
            var before = sources.Select(SnapshotMotion).ToList();

            var avatar = CreateAvatar();
            AddRenderer(avatar.Root, "Body", ("X", 30f), ("Y", 0f), ("Z", 0f));
            avatar.Fec.removeZeroBlendShapeCurves = true;
            avatar.Fec.defaultFacialExpressionMotion = userDefault;
            var clipExpression = Expression(expressionClip);
            var treeExpression = Expression(tree);
            SetGroupFacialExpressions(avatar.Fec, clipExpression, treeExpression);

            var buildMotions = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec);
            var clipResult = (AnimationClip)Track(buildMotions.GetExpressionMotion(clipExpression));
            var treeResult = (BlendTree)Track(buildMotions.GetExpressionMotion(treeExpression));
            Track(treeResult.children.Select(child => child.motion));
            var defaultMotion = (AnimationClip)Track(buildMotions.DefaultMotion);

            Assert.That(GetBlendShapeValues(clipResult).Keys, Is.EquivalentTo(new[] { "Body:Z" }), "The test needs expression motions whose curves are removed.");
            Assert.That(GetBlendShapeValues((AnimationClip)treeResult.children[0].motion).Keys, Is.EquivalentTo(new[] { "Body:Z" }));
            Assert.That(GetBlendShapeValues(defaultMotion), Is.EquivalentTo(new Dictionary<string, float>
            {
                { "Body:Y", 50f },
                { "Body:Z", 0f },
            }));

            Assert.That(sources.Select(SnapshotMotion), Is.EqualTo(before));
            foreach (var source in sources)
            {
                Assert.That(EditorUtility.IsDirty(source), Is.False, source.name);
            }
        }

        [Test]
        public void ZeroCurveRemoval_OnlyKeptZeroCurvesAreReset()
        {
            var avatar = CreateAvatar();
            AddRenderer(avatar.Root, "Body", ("X", 30f), ("Y", 20f));
            var removed = Expression(CreateClip("Removed", ("Body", "X", Constant(0f))), ZeroCurveRemovalMode.Remove);
            var kept = Expression(CreateClip("Kept", ("Body", "Y", Constant(0f))), ZeroCurveRemovalMode.Keep);
            SetGroupFacialExpressions(avatar.Fec, removed, kept);

            var buildMotions = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec);
            Track(buildMotions.GetExpressionMotion(removed));
            var defaultMotion = (AnimationClip)Track(buildMotions.DefaultMotion);

            Assert.That(defaultMotion.name, Is.EqualTo("Default Facial Expression (Reset)"));
            Assert.That(GetBlendShapeValues(defaultMotion), Is.EquivalentTo(new Dictionary<string, float> { { "Body:Y", 20f } }));
        }

        [Test]
        public void ZeroCurveRemoval_WhenOnlyRemovedCurvesDifferFromScene_ReturnsNullDefaultMotion()
        {
            var avatar = CreateAvatar();
            AddRenderer(avatar.Root, "Body", ("X", 30f));
            avatar.Fec.removeZeroBlendShapeCurves = true;
            var expression = Expression(CreateClip("Removed", ("Body", "X", Constant(0f))));
            SetGroupFacialExpressions(avatar.Fec, expression);

            var buildMotions = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec);
            Track(buildMotions.GetExpressionMotion(expression));

            Assert.That(buildMotions.DefaultMotion, Is.Null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ApplyLayer_ExpressionStatesUseMotionsFromBuildMotions(bool removeZeroBlendShapeCurves)
        {
            var avatar = CreateAvatar();
            avatar.Fec.removeZeroBlendShapeCurves = removeZeroBlendShapeCurves;
            var gestureClip = CreateClip("Gesture", ("Body", "X", Constant(0f)), ("Body", "Y", Constant(100f)));
            var menuClip = CreateClip("Menu", ("Body", "X", Constant(0f)), ("Body", "Z", Constant(100f)));
            var preset = CreateTemporary<FacialExpressionGesturePreset>();
            preset.fist = Expression(gestureClip);
            avatar.Fec.facialExpressionGesturePresets = new List<FacialExpressionGesturePreset> { preset };
            var menuExpression = Expression(menuClip);
            SetGroupFacialExpressions(avatar.Fec, menuExpression);

            var buildMotions = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec);
            var expectedGestureMotion = Track(buildMotions.GetExpressionMotion(preset.fist));
            var expectedMenuMotion = Track(buildMotions.GetExpressionMotion(menuExpression));
            var stateMotions = BuildApplyLayerStateMotions(avatar.Fec, buildMotions);

            Assert.That(ReferenceEquals(expectedGestureMotion, gestureClip), Is.EqualTo(!removeZeroBlendShapeCurves));
            Assert.That(ReferenceEquals(expectedMenuMotion, menuClip), Is.EqualTo(!removeZeroBlendShapeCurves));
            Assert.That(stateMotions.Count(motion => motion == expectedGestureMotion), Is.EqualTo(4), "Left Gesture, Left Gesture (Fixed), Right Gesture and Right Gesture (Fixed)");
            Assert.That(stateMotions.Count(motion => motion == expectedMenuMotion), Is.EqualTo(1));
        }

        [Test]
        public void ZeroCurveRemoval_LogsRemovedCurveAndClipCountsInOneLine()
        {
            var avatar = CreateAvatar();
            avatar.Fec.removeZeroBlendShapeCurves = true;
            avatar.Fec.defaultFacialExpressionMotion = CreateClip("User Default", ("Body", "Y", Constant(0f)), ("Body", "W", Constant(10f)));
            var twoZeros = CreateClip("Two Zeros", ("Body", "X", Constant(0f)), ("Body", "Y", Constant(0f)), ("Body", "Z", Constant(100f)));
            var oneZero = CreateClip("One Zero", ("Body", "X", Constant(0f)), ("Body", "Z", Constant(50f)));
            var expressions = new[] { Expression(twoZeros), Expression(oneZero), Expression(twoZeros) };
            SetGroupFacialExpressions(avatar.Fec, expressions);

            FacialExpressionBuildMotions buildMotions = null;
            var logs = CaptureFacialExpressionControllerLogs(() => buildMotions = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec));
            Track(expressions.Select(buildMotions.GetExpressionMotion));
            Track(buildMotions.DefaultMotion);

            Assert.That(logs, Is.EqualTo(new[] { (LogType.Log, "[FacialExpressionController] Removed zero-value blend shape curves. Curves: 4, Clips: 3.") }));
        }

        [Test]
        public void ZeroCurveRemoval_SameClipRemovedInSeveralMotions_IsCountedOnce()
        {
            var avatar = CreateAvatar();
            avatar.Fec.removeZeroBlendShapeCurves = true;
            var shared = CreateClip("Shared", ("Body", "X", Constant(0f)), ("Body", "Y", Constant(100f)));
            avatar.Fec.defaultFacialExpressionMotion = shared;
            var tree = Create1DTree("Expression Tree", shared, CreateClip("Leaf", ("Body", "Y", Constant(50f))));
            var clipExpression = Expression(shared);
            var treeExpression = Expression(tree);
            SetGroupFacialExpressions(avatar.Fec, clipExpression, treeExpression);

            FacialExpressionBuildMotions buildMotions = null;
            var logs = CaptureFacialExpressionControllerLogs(() => buildMotions = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec));
            Track(buildMotions.GetExpressionMotion(clipExpression));
            Track(((BlendTree)Track(buildMotions.GetExpressionMotion(treeExpression))).children.Select(child => child.motion));
            Track(buildMotions.DefaultMotion);

            Assert.That(logs, Is.EqualTo(new[] { (LogType.Log, "[FacialExpressionController] Removed zero-value blend shape curves. Curves: 1, Clips: 1.") }));
        }

        [TestCase(true, 100f)]
        [TestCase(false, 0f)]
        public void ZeroCurveRemoval_NothingRemoved_DoesNotLog(bool removeZeroBlendShapeCurves, float value)
        {
            var avatar = CreateAvatar();
            avatar.Fec.removeZeroBlendShapeCurves = removeZeroBlendShapeCurves;
            SetGroupExpressions(avatar.Fec, CreateClip("Expression", ("Body", "X", Constant(value))));

            var logs = CaptureFacialExpressionControllerLogs(() => FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec));

            Assert.That(logs, Is.Empty);
        }

        private sealed class TestAvatar
        {
            public GameObject Root;
            public FacialExpressionController Fec;
        }

        private TestAvatar CreateAvatar()
        {
            var root = Track(new GameObject("FecBuildMotionsTestAvatar"));
            var fecObject = new GameObject("FacialExpressionController");
            fecObject.transform.SetParent(root.transform, false);
            var fec = fecObject.AddComponent<FacialExpressionController>();
            fec.generateDefaultFacialExpressionAnimation = false;
            fec.defaultFacialExpressionMotion = null;
            fec.transitionDuration = 0.1f;
            fec.facialExpressionGesturePresets = new List<FacialExpressionGesturePreset>();
            fec.facialExpressionGroups = new List<FacialExpressionGroup>();

            return new TestAvatar { Root = root, Fec = fec };
        }

        private SkinnedMeshRenderer AddRenderer(GameObject root, string name, params (string shape, float weight)[] blendShapes)
        {
            var rendererObject = new GameObject(name);
            rendererObject.transform.SetParent(root.transform, false);
            var renderer = rendererObject.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = Track(CreateMesh(blendShapes.Select(blendShape => blendShape.shape)));
            for (var i = 0; i < blendShapes.Length; i++)
            {
                renderer.SetBlendShapeWeight(i, blendShapes[i].weight);
            }

            return renderer;
        }

        private void SetGroupExpressions(FacialExpressionController fec, params Motion[] motions)
        {
            var group = CreateTemporary<FacialExpressionGroup>();
            group.facialExpressions = motions
                .Select((motion, index) => new FacialExpression { facialExpressionName = $"Expression {index + 1}", motion = motion })
                .ToList();
            fec.facialExpressionGroups = new List<FacialExpressionGroup> { group };
        }

        private void SetGroupFacialExpressions(FacialExpressionController fec, params FacialExpression[] facialExpressions)
        {
            var group = CreateTemporary<FacialExpressionGroup>();
            group.facialExpressions = facialExpressions.ToList();
            fec.facialExpressionGroups = new List<FacialExpressionGroup> { group };
        }

        private static FacialExpression Expression(Motion motion, ZeroCurveRemovalMode zeroCurveRemoval = ZeroCurveRemovalMode.UseControllerSetting)
        {
            return new FacialExpression { motion = motion, zeroCurveRemoval = zeroCurveRemoval };
        }

        private BlendTree Create1DTree(string name, params Motion[] children)
        {
            var tree = CreateTemporary(new BlendTree
            {
                name = name,
                blendType = BlendTreeType.Simple1D,
                blendParameter = "FecTestBlend",
                useAutomaticThresholds = false,
            });
            for (var i = 0; i < children.Length; i++)
            {
                tree.AddChild(children[i], i);
            }

            return tree;
        }

        private BlendTree CreateDirectTree(string name, params Motion[] children)
        {
            var tree = CreateTemporary(new BlendTree
            {
                name = name,
                blendType = BlendTreeType.Direct,
            });
            foreach (var child in children)
            {
                tree.AddChild(child);
            }

            return tree;
        }

        private List<Motion> BuildApplyLayerStateMotions(FacialExpressionController fec, FacialExpressionBuildMotions buildMotions)
        {
            var blank = Track(new AnimationClip { name = "blank" });
            var controller = Track(new AnimatorController { name = "FecBuildMotionsTestController" });
            controller.AddLayer(new ApplyFacialExpressionLayerBuilder(blank, fec, buildMotions).Build());
            Track(EditorUtility.CollectDependencies(new Object[] { controller }));
            return CollectStates(controller.layers.Single().stateMachine).Select(state => state.motion).ToList();
        }

        private static IEnumerable<AnimatorState> CollectStates(AnimatorStateMachine stateMachine)
        {
            return stateMachine.states
                .Select(child => child.state)
                .Concat(stateMachine.stateMachines.SelectMany(child => CollectStates(child.stateMachine)));
        }

        private static List<(LogType type, string message)> CaptureFacialExpressionControllerLogs(System.Action action)
        {
            var messages = new List<(LogType type, string message)>();

            void OnLogMessageReceived(string condition, string stackTrace, LogType type)
            {
                if ((type == LogType.Log || type == LogType.Warning) && condition.StartsWith("[FacialExpressionController]", System.StringComparison.Ordinal))
                {
                    messages.Add((type, condition));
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

        private AnimatorControllerLayer BuildDefaultLayer(FacialExpressionController fec, Motion defaultMotion)
        {
            var blank = Track(new AnimationClip { name = "blank" });
            var layer = new DefaultFacialExpressionLayerBuilder(blank, fec, defaultMotion, WaitClipTargetPath).Build();
            Track(layer.stateMachine);
            Track(layer.stateMachine.states.Select(child => child.state).ToArray());
            return layer;
        }

        private static float GetWaitCurveEndTime(AnimationClip clip)
        {
            var waitCurve = AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve(WaitClipTargetPath, typeof(Transform), "m_LocalPosition.x"));
            Assert.That(waitCurve, Is.Not.Null, clip.name);
            return waitCurve.keys.Last().time;
        }

        private BlendTree CreateClipLessTree(string kind)
        {
            var tree = CreateTemporary(new BlendTree
            {
                name = $"Clip-less Tree ({kind})",
                blendType = BlendTreeType.Simple1D,
                blendParameter = "FecTestBlend",
                useAutomaticThresholds = false,
            });

            switch (kind)
            {
                case "Empty":
                    break;
                case "NullChildren":
                    tree.children = new[]
                    {
                        new ChildMotion { motion = null, threshold = 0f, timeScale = 1f },
                        new ChildMotion { motion = null, threshold = 1f, timeScale = 1f },
                    };
                    break;
                case "NestedEmpty":
                    tree.AddChild(CreateTemporary(new BlendTree { name = "Empty Subtree" }), 0f);
                    break;
                default:
                    Assert.Fail($"Unknown kind: {kind}");
                    break;
            }

            return tree;
        }

        private static void AssertModeCondition(AnimatorStateTransition transition, AnimatorConditionMode mode)
        {
            Assert.That(transition.conditions.Length, Is.EqualTo(1));
            Assert.That(transition.conditions[0].parameter, Is.EqualTo(SyncParameters.FacialExpressionMode.name));
            Assert.That(transition.conditions[0].mode, Is.EqualTo(mode));
            Assert.That(transition.conditions[0].threshold, Is.EqualTo(FacialExpressionModeType.Inactive));
        }

        private AnimationClip CreateClip(string name, params (string path, string shape, AnimationCurve curve)[] curves)
        {
            var clip = Track(new AnimationClip { name = name, frameRate = 60f });
            foreach (var (path, shape, curve) in curves)
            {
                clip.SetCurve(path, typeof(SkinnedMeshRenderer), "blendShape." + shape, curve);
            }

            return clip;
        }

        private static AnimationCurve Constant(float value)
        {
            return AnimationCurve.Constant(0f, 1f, value);
        }

        private static List<string> GetCurveKeys(AnimationClip clip)
        {
            return AnimationUtility.GetCurveBindings(clip)
                .Select(binding => $"{binding.path}|{binding.type.Name}|{binding.propertyName}")
                .ToList();
        }

        private static Dictionary<string, float> GetBlendShapeValues(AnimationClip clip)
        {
            return AnimationUtility.GetCurveBindings(clip)
                .Where(FacialExpressionBuildMotions.IsBlendShapeBinding)
                .ToDictionary(
                    binding => $"{binding.path}:{binding.propertyName.Substring("blendShape.".Length)}",
                    binding => AnimationUtility.GetEditorCurve(clip, binding).Evaluate(0f));
        }

        private static string SnapshotMotion(Motion motion)
        {
            var builder = new StringBuilder();
            AppendSnapshot(builder, motion);
            return builder.ToString();
        }

        private static void AppendSnapshot(StringBuilder builder, Motion motion)
        {
            switch (motion)
            {
                case AnimationClip clip:
                    builder.AppendLine($"clip {clip.name} length={Format(clip.length)}");
                    foreach (var binding in AnimationUtility.GetCurveBindings(clip).OrderBy(binding => binding.path).ThenBy(binding => binding.propertyName))
                    {
                        builder.Append($"  {binding.path}|{binding.type.Name}|{binding.propertyName}:");
                        foreach (var key in AnimationUtility.GetEditorCurve(clip, binding).keys)
                        {
                            builder.Append($" ({Format(key.time)},{Format(key.value)},{Format(key.inTangent)},{Format(key.outTangent)})");
                        }

                        builder.AppendLine();
                    }

                    break;
                case BlendTree tree:
                    builder.AppendLine($"tree {tree.name} type={tree.blendType} parameter={tree.blendParameter}");
                    foreach (var child in tree.children)
                    {
                        builder.AppendLine($"  child threshold={Format(child.threshold)} timeScale={Format(child.timeScale)} motion={AssetDatabase.GetAssetPath(child.motion)}");
                        AppendSnapshot(builder, child.motion);
                    }

                    break;
            }
        }

        private static string Format(float value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        private string CreateTemporaryAssetFolder()
        {
            var folderGuid = AssetDatabase.CreateFolder("Assets", TemporaryFolderName);
            var folderPath = AssetDatabase.GUIDToAssetPath(folderGuid);
            Assert.That(folderPath, Is.Not.Empty, "Temporary asset folder could not be created.");
            _assetPaths.Add(folderPath);
            return folderPath;
        }

        private static T SaveAsset<T>(T asset, string assetPath) where T : Object
        {
            AssetDatabase.CreateAsset(asset, assetPath);
            AssetDatabase.SaveAssets();
            var saved = AssetDatabase.LoadAssetAtPath<T>(assetPath);
            Assert.That(saved, Is.Not.Null, $"Asset could not be created: {assetPath}");
            return saved;
        }

        private static Mesh CreateMesh(IEnumerable<string> blendShapeNames)
        {
            var mesh = new Mesh
            {
                name = "FecBuildMotionsTestMesh",
                vertices = new[]
                {
                    Vector3.zero,
                    Vector3.right,
                    Vector3.up,
                },
                triangles = new[] { 0, 1, 2 },
            };
            var deltaVertices = new[]
            {
                Vector3.forward,
                Vector3.forward,
                Vector3.forward,
            };
            var deltaNormals = new Vector3[3];
            var deltaTangents = new Vector3[3];
            foreach (var blendShapeName in blendShapeNames)
            {
                mesh.AddBlendShapeFrame(blendShapeName, 100f, deltaVertices, deltaNormals, deltaTangents);
            }

            return mesh;
        }

        private T CreateTemporary<T>() where T : ScriptableObject
        {
            return Track(ScriptableObject.CreateInstance<T>());
        }

        private T CreateTemporary<T>(T instance) where T : Object
        {
            return Track(instance);
        }

        private T Track<T>(T instance) where T : Object
        {
            if (instance != null)
            {
                _temporaryObjects.Add(instance);
            }

            return instance;
        }

        private void Track(IEnumerable<Object> instances)
        {
            foreach (var instance in instances)
            {
                Track(instance);
            }
        }
    }
}
