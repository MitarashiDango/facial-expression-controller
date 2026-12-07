using System;
using System.Collections.Generic;
using UnityEngine;

namespace MitarashiDango.FacialExpressionController
{
    [Serializable]
    public class FacialExpression
    {
        public string facialExpressionName = "";
        public Motion motion;
        public Texture2D menuIcon;
        public TrackingControlType eyeControlType;
        public TrackingControlType mouthControlType;

        [Tooltip("ビルド時に値が 0 のブレンドシェイプカーブを除去するかどうかを設定します。「全体の設定に従う」の場合は、Facial Expression Controller の「値が 0 のカーブを除去する」の設定が適用されます。")]
        public ZeroCurveRemovalMode zeroCurveRemoval;

        [Tooltip("この表情の適用中における Blendshapes Set のウェイトを設定します。対象は Facial Expression Controller の「制御する Blendshapes Set」に含まれるセットのみです。未指定のセットには「表情適用中のウェイト」が適用されます。")]
        public List<FaceTrackingBlendshapesSetWeight> faceTrackingBlendshapesSetWeights = new List<FaceTrackingBlendshapesSetWeight>();

        public string FacialExpressionName => !string.IsNullOrEmpty(facialExpressionName) ? facialExpressionName : motion != null ? motion.name : "";
    }
}