using System;
using System.Collections.Generic;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using AutoGenEnums;
using Common;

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

            // 행렬 곱셈이 거꾸로이면 화면이 검게 나온다. 까닭을 알리고 끝낸다
            if (!Common.MatrixOrder.IsCorrect())
            {
                MessageBox.Show("행렬 곱셈의 앞뒤가 바뀌어 화면을 그릴 수 없습니다.\n" +
                    "실행 폴더의 csgl3d.exe.config 에 <useLegacyJit enabled=\"1\" /> 이 있는지 확인하세요.", "게임엔진");
                return;
            }

            KoreaVillage.KoreaPieces.Register();          // 구조물을 읽거나 그리기 전에 게임의 부재를 엔진에 알린다

            //Application.Run(new FormTilePack());          // 타일팩커
            Application.Run(new FormTerrain2());
            //Application.Run(new FormLSystemTree());
            //Application.Run(new FormAni());               // 캐릭터 애니메이션 확인용 폼
            //Application.Run(new FormTileSplit());
            //Application.Run(new FormRaw16Viewer(filePath));
            //Application.Run(new FormTerrainRegion());
            //Application.Run(new FormUnifiedModel()); // obj파일이 여러개의 그룹으로 나뉜 경우에 하나의 그룹으로
            //Application.Run(new FormImpostor());
        }
    }
}