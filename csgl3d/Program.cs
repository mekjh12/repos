using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using AutoGenEnums;

namespace csgl3d
{
    internal static class Program
    {
        /// <summary>
        /// 해당 애플리케이션의 주 진입점입니다.
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {
            // 첫 번째 인자(args[0])가 파일의 경로입니다.
            string filePath = "";
            if (args.Length > 0) filePath = args[0];

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            //Application.Run(new FormTilePack());          // 타일팩커
            Application.Run(new FormTerrain2());
            //Application.Run(new FormLSystemTree());
            //Application.Run(new FormAni());               // 캐릭터 애니메이션 확인용 폼
            //Application.Run(new WindTreeForm());            // 나무 흔들림 렌더링
            //Application.Run(new FormTileSplit());
            //Application.Run(new FormRaw16Viewer(filePath));
            //Application.Run(new FormTerrainRegion());
            //Application.Run(new FormUnifiedModel()); // obj파일이 여러개의 그룹으로 나뉜 경우에 하나의 그룹으로
            //Application.Run(new FormImpostor());
        }
    }
}
