using System.Collections.Generic;
using UnityEngine;

namespace Nerdova.Blackbox.Demo
{
    // Flies between random points and burns fuel on the way. Out of fuel it should head home and be recycled, but it
    // only does that when the tank is exactly empty: the bug this demo asks you to find with Blackbox.
    public class Drone : MonoBehaviour
    {
        [SerializeField] private float _speed = 3f;
        [SerializeField] private float _burnPerSecond = 1f;
        [SerializeField] private float _area = 8f;

        private Vector3 _target;
        private float _fuel;

        // Every drone in the scene, kept up to date so the yard never has to search for them.
        public static readonly List<Drone> All = new();

        public float Fuel => _fuel;

        public bool Stranded => _fuel < 0f;

        private void OnEnable() => All.Add(this);

        private void OnDisable() => All.Remove(this);

        private void Start()
        {
            _fuel = Random.Range(4f, 9f);
            PickTarget();
        }

        private void Update()
        {
            if (Stranded)
                return;

            transform.position = Vector3.MoveTowards(transform.position, _target, _speed * Time.deltaTime);
            if ((transform.position - _target).sqrMagnitude < 0.01f)
                PickTarget();

            _fuel -= _burnPerSecond * Time.deltaTime;
            if (_fuel == 0f)
            {
                ScoreKeeper.Instance.Delivered++;
                Destroy(gameObject);
            }
        }

        private void PickTarget() => _target = new Vector3(Random.Range(-_area, _area), transform.position.y, Random.Range(-_area, _area));
    }
}
