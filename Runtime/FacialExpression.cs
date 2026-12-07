using System;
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

        [Tooltip("ビルド時にこの表情のアニメーションから値が 0 のブレンドシェイプカーブを取り除くかどうかを選びます。「全体の設定に従う」を選ぶと、Facial Expression Controller の「値が 0 のカーブを除去する」の設定に従います。")]
        public ZeroCurveRemovalMode zeroCurveRemoval;

        public string FacialExpressionName => !string.IsNullOrEmpty(facialExpressionName) ? facialExpressionName : motion != null ? motion.name : "";
    }
}