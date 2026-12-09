using System.Linq;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace MitarashiDango.FacialExpressionController.Editor
{
    public static class FaceRendererResolver
    {
        /// <summary>
        /// アバターのルートオブジェクトから、表情編集およびアニメーション生成に用いる SkinnedMeshRenderer を解決する。
        /// </summary>
        /// <param name="avatarRootObject">アバターのルートオブジェクト</param>
        /// <returns>表情用の SkinnedMeshRenderer。解決できない場合は null。</returns>
        public static SkinnedMeshRenderer Resolve(GameObject avatarRootObject)
        {
            if (avatarRootObject == null)
            {
                return null;
            }

            return Resolve(avatarRootObject.GetComponent<VRCAvatarDescriptor>(), avatarRootObject);
        }

        /// <summary>
        /// 表情編集およびアニメーション生成に用いる SkinnedMeshRenderer を解決する。<br />
        /// 優先順位:<br />
        /// (1) アバター配下で最初に見つかった FacialExpressionController で指定された顔メッシュ<br />
        /// (2) Viseme 用の SkinnedMeshRenderer<br />
        /// (3) フェイストラッキング用の SkinnedMeshRenderer のうち、Viseme 用ブレンドシェイプを持つ最初のもの<br />
        /// (4) まばたき用の SkinnedMeshRenderer<br />
        /// (5) アバター直下の "Body" が持つ SkinnedMeshRenderer（旧仕様互換）<br />
        /// 自動解決にフォールバックすると指定の誤りに気づけないため、Mesh が未設定の場合やアバター階層外にある場合でも、指定された顔メッシュをそのまま返す。
        /// </summary>
        /// <param name="ad">アバターの VRCAvatarDescriptor</param>
        /// <param name="avatarRootObject">アバターのルートオブジェクト</param>
        /// <returns>表情用の SkinnedMeshRenderer。解決できない場合は null。</returns>
        public static SkinnedMeshRenderer Resolve(VRCAvatarDescriptor ad, GameObject avatarRootObject)
        {
            var fec = avatarRootObject != null
                ? avatarRootObject.GetComponentsInChildren<FacialExpressionController>(true).FirstOrDefault()
                : null;
            if (fec != null && fec.faceRenderer != null)
            {
                return fec.faceRenderer;
            }

            if (ad != null
                && ad.lipSync == VRC.SDKBase.VRC_AvatarDescriptor.LipSyncStyle.VisemeBlendShape
                && ad.VisemeSkinnedMesh != null)
            {
                return ad.VisemeSkinnedMesh;
            }

            var lipSyncBlendShapes = BlendShapeCatalog.GetLipSyncBlendShapes(ad);
            var lipSyncRenderer = BlendShapeCatalog.GetLipSyncRenderers(ad)
                .FirstOrDefault(smr => lipSyncBlendShapes.Any(name => smr.sharedMesh.GetBlendShapeIndex(name) >= 0));
            if (lipSyncRenderer != null)
            {
                return lipSyncRenderer;
            }

            if (ad != null
                && ad.enableEyeLook
                && ad.customEyeLookSettings.eyelidType == VRCAvatarDescriptor.EyelidType.Blendshapes
                && ad.customEyeLookSettings.eyelidsSkinnedMesh != null)
            {
                return ad.customEyeLookSettings.eyelidsSkinnedMesh;
            }

            var body = avatarRootObject != null ? avatarRootObject.transform.Find("Body") : null;
            return body != null ? body.GetComponent<SkinnedMeshRenderer>() : null;
        }
    }
}
