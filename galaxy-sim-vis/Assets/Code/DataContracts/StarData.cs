using UnityEngine;

namespace Galaxy.DataContracts
{
    [System.Serializable]
    public class Star
    {
        public Vec3 position;
        public Vec3 velocity;
        public ParticleColor color;
        public float size;
        public float metal;
        public float metal_ox;
        public float age;
        public float mass = 0f;
        public float lifetime = 0f;

    }

    [System.Serializable]
    public class StarList
    {
        public Star[] stars;
    }
    [System.Serializable]
    public class Frame
    {
        public float time = 0f;

        public Star[] stars;
    }

    [System.Serializable]
    public class FrameList
    {
        public Frame[] frames;
    }
}
