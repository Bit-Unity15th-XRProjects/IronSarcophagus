using IronSarcophagus.Core;
using UnityEngine;

namespace IronSarcophagus.Tank
{
    /// <summary>
    /// 전차 부위별 콜라이더에 붙이는 마커 컴포넌트.
    /// FireSystem / EnemyProjectile 이 착탄 콜라이더에서 이 컴포넌트를 읽어
    /// DamageInfo.HitPart를 결정한다.
    ///
    /// 레이어 자동 할당:
    ///   컴포넌트 추가 시 및 런타임 Awake()에서 LayerName 레이어를 자동으로 설정한다.
    ///   레이어가 없으면 경고 로그 출력 — Project Settings > Tags and Layers에서 추가 필요.
    /// </summary>
    public class TankPartCollider : MonoBehaviour
    {
        /// <summary>스플래시 차폐에 사용할 레이어 이름. FireSystem._splashOcclusionMask와 일치해야 한다.</summary>
        public const string LayerName = "TankGeometry";

        [SerializeField] public TankPart Part = TankPart.Turret;

        private void Awake() => AssignLayer();

#if UNITY_EDITOR
        // 에디터에서 컴포넌트를 처음 추가할 때 호출
        private void Reset() => AssignLayer();

        // 인스펙터에서 값이 바뀔 때마다 재확인
        private void OnValidate() => AssignLayer();
#endif

        private void AssignLayer()
        {
            int layer = LayerMask.NameToLayer(LayerName);
            if (layer == -1)
            {
                Debug.LogWarning($"[TankPartCollider] '{LayerName}' 레이어가 없습니다. " +
                                 "Project Settings > Tags and Layers에서 추가해 주세요.");
                return;
            }

            if (gameObject.layer != layer)
                gameObject.layer = layer;
        }
    }
}
