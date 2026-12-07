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
