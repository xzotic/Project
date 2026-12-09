using UnityEngine;

namespace PurgeFPS.World
{
    /// <summary>Makes a light flicker like a flame or a failing lamp.</summary>
    [RequireComponent(typeof(Light))]
    public class FlickerLight : MonoBehaviour
    {
        [Tooltip("How far the intensity dips (0 = steady, 1 = goes fully dark).")]
        [Range(0f, 1f)] public float amount = 0.25f;

        [Tooltip("Flicker speed.")]
        public float speed = 6f;

        [Tooltip("Chance per second of a short blackout (failing lamps).")]
        [Range(0f, 1f)] public float dropoutChance = 0f;

        Light lamp;
        float baseIntensity;
        float seed;
        float dropoutUntil;

        void Awake()
        {
            lamp = GetComponent<Light>();
            baseIntensity = lamp.intensity;
            seed = Random.value * 100f;
        }

        void Update()
        {
            if (dropoutChance > 0f && Random.value < dropoutChance * Time.deltaTime)
                dropoutUntil = Time.time + Random.Range(0.05f, 0.4f);

            if (Time.time < dropoutUntil)
            {
                lamp.intensity = baseIntensity * 0.05f;
                return;
            }

            float n = Mathf.PerlinNoise(seed, Time.time * speed);
            lamp.intensity = baseIntensity * (1f - amount * n);
        }
    }
}
