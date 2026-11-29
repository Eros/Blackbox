using System.Linq;
using UnityEngine;

namespace Nerdova.Blackbox.Demo
{
    // Launches drones, reports metrics, sets up a watch for the bug, and shows what to try.
    public class DroneYard : MonoBehaviour
    {
        [SerializeField] private GameObject _dronePrefab;
        [SerializeField] private float _interval = 0.75f;

        private float _timer;

        private void Awake()
        {
            ScoreKeeper.Reset();
            // The first stranded drone saves the last 30 seconds as a recording and pauses, so you can look back at it.
            Watches.Add("stranded drone", () => FindObjectsByType<Drone>(FindObjectsSortMode.None).Any(drone => drone.Stranded), WatchAction.Save | WatchAction.Pause, 60f);
        }

        private void Update()
        {
            _timer += Time.deltaTime;
            if (_timer >= _interval)
            {
                _timer = 0f;
                var position = new Vector3(Random.Range(-6f, 6f), 0.5f, Random.Range(-6f, 6f));
                Blackbox.Spawn(_dronePrefab, position, Quaternion.identity, transform);
                ScoreKeeper.Instance.Launched++;
                if (ScoreKeeper.Instance.Launched % 10 == 0)
                    Blackbox.Mark($"{ScoreKeeper.Instance.Launched} drones launched");
            }

            var drones = FindObjectsByType<Drone>(FindObjectsSortMode.None);
            Blackbox.Metric("Drones flying", drones.Count(drone => !drone.Stranded));
            Blackbox.Metric("Drones stranded", drones.Count(drone => drone.Stranded));
        }

        private void OnGUI()
        {
            const string guide =
                "Blackbox demo: drones should be recycled when their fuel runs out, but they get stranded instead.\n" +
                "F5 saves a state, F9 loads it (paused). Window > Blackbox > Timeline scrubs the last 30 s;\n" +
                "re-simulate to the frame a drone strands and put a breakpoint in Drone.Update.\n" +
                "The 'stranded drone' watch saves a recording and pauses the first time it happens.";
            var score = ScoreKeeper.Instance;
            GUI.Label(new Rect(10, 10, 760, 90), $"{guide}\nLaunched {score.Launched}, delivered {score.Delivered}");
        }
    }
}
