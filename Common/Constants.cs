namespace Common
{
    public static class Constants
    {
        public const float Pi = 3.14159265359f;
        public const float TwoPi = 6.28318530718f;
        public const float HalfPi = 1.57079632679f;

        public const int MAX_INSTANCES = 100_000;       // 최대 인스턴스 수
        public const int MAX_BATCHES = 64;              // 최대 배치 수

        public const float TERRAIN_VERTICAL_SCALE = 1690.0f;

        public static float CAMERA_MOVE_DELTA = 0.10f;
        public const int GROUND_FOG_MAX_INSTANCES = 5_000;

        public const int TERRAIN_REGION_SIZE = 9216;
        public const int TERRAIN_TILE_SIZE = 1024;          // 1024+1
        public const int TERRAIN_TILE_SIZE_LOW = 1024;
        public const int TERRAIN_TILE_SIZE_HIGH = 256;
        public const int TERRAIN_ZONE_SIZE = 256;
        public const float TERRAIN_FAULT_SCALE = 0.001f;

        public const int TILE_RADIUS = 3;
        public const float FADE_DURATION = 0.2f;

        public const float TessMin = 1.0f;
        public const float TessMax = 64.0f;
        public const float DistMin = 0.0f;
        public const float DistMax = 3000.0f;

        public const float HIZ_BUFFER_TESS_MIN = 1.0f;
        public const float HIZ_BUFFER_TESS_MAX = 16.0f;
        public const float HIZ_BUFFER_DIST_MIN = 0.0f;
        public const float HIZ_BUFFER_DIST_MAX = 3000.0f;

        public const int ZONESTREAMER_NOMARL_ZONE_RADIUS = 4;
        public const int ZONESTREAMER_HIGH_ZONE_RADIUS = 2;
    }
}
