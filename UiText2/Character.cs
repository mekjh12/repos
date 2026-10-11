namespace UiText2
{
    /// <summary>
    /// 문자 하나의 텍스처 좌표·크기·오프셋 데이터
    /// </summary>
    public class Character
    {
        private readonly int id;
        private readonly double xTextureCoord;
        private readonly double yTextureCoord;
        private readonly double xMaxTextureCoord;
        private readonly double yMaxTextureCoord;
        private readonly double xOffset;
        private readonly double yOffset;
        private readonly double sizeX;
        private readonly double sizeY;
        private readonly double xAdvance;

        public Character(int id,
            double xTextureCoord, double yTextureCoord,
            double xTexSize, double yTexSize,
            double xOffset, double yOffset,
            double sizex, double sizeY,
            double xAdvance)
        {
            this.id = id;
            this.xTextureCoord = xTextureCoord;
            this.yTextureCoord = yTextureCoord;
            this.xOffset = xOffset;
            this.yOffset = yOffset;
            this.sizeX = sizex;
            this.sizeY = sizeY;
            this.xMaxTextureCoord = xTexSize + xTextureCoord;
            this.yMaxTextureCoord = yTexSize + yTextureCoord;
            this.xAdvance = xAdvance;
        }

        public int ID => id;
        public double TextureCoordX => xTextureCoord;
        public double TextureCoordY => yTextureCoord;
        public double MaxTextureCoordX => xMaxTextureCoord;
        public double MaxTextureCoordY => yMaxTextureCoord;
        public double OffsetX => xOffset;
        public double OffsetY => yOffset;
        public double SizeX => sizeX;
        public double SizeY => sizeY;
        public double Advance => xAdvance;
    }
}