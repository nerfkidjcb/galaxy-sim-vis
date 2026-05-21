namespace Galaxy.DataContracts
{
    [System.Serializable]
    public class SelectedStar
    {
        public Vec3 position;
        public Vec3 velocity;
        public ParticleColor color;
        public float size;
        public float metal;
        public float metal_ox;
        public float age;
        public float mass = 0f;
        public float spinScore = 0f;
    }

    [System.Serializable]
    public class SelectedStarFile
    {
        public SelectedStar[] stars;
    }
}
