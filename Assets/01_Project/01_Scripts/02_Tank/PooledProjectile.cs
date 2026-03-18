using System.Collections;
using UnityEngine;

namespace IronSarcophagus.Tank
{
    /// <summary>
    /// 오브젝트 풀링 투사체 컴포넌트.
    /// ProjectilePoolManager가 생성한 프리팹에 부착한다.
    ///
    /// 역할:
    ///   - 활성화 시 수명 타이머 시작 → 만료되면 풀에 반납
    ///   - 비활성화 시 타이머 정지
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class PooledProjectile : MonoBehaviour
    {
        [SerializeField] private float _lifetime = 5f;

        private ProjectileType _type;
        private Coroutine      _returnCoroutine;

        /// <summary>ProjectilePoolManager가 생성 시점에 호출하여 타입을 주입한다.</summary>
        public void SetType(ProjectileType type) => _type = type;

        private void OnEnable()
        {
            _returnCoroutine = StartCoroutine(ReturnAfterLifetime());
        }

        private void OnDisable()
        {
            if (_returnCoroutine != null)
            {
                StopCoroutine(_returnCoroutine);
                _returnCoroutine = null;
            }
        }

        private IEnumerator ReturnAfterLifetime()
        {
            yield return new WaitForSeconds(_lifetime);
            ProjectilePoolManager.Instance.Release(_type, gameObject);
        }
    }
}
