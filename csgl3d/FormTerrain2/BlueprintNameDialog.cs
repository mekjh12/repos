using System.Drawing;
using System.Windows.Forms;

namespace csgl3d
{
    /// <summary>
    /// # 도면 이름 창 (BlueprintNameDialog)
    /// 새 도면의 이름을 받는다. 게임 안의 UI 에는 글 입력칸이 없고, 윈도우 창이어야 한글이 잘 써진다
    ///
    /// - Enter = 저장, Esc = 취소
    /// </summary>
    internal sealed class BlueprintNameDialog : Form
    {
        private const int DIALOG_WIDTH = 340;       // 창 안쪽의 너비 (px)
        private const int DIALOG_HEIGHT = 110;      // 창 안쪽의 높이 (px)
        private const int MARGIN = 14;              // 창 둘레의 여백 (px)

        private readonly TextBox _textBox;          // 이름을 적는 칸

        /// <summary>적은 이름</summary>
        public string BlueprintName => _textBox.Text;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="defaultName">처음에 적혀 있는 이름. 모두 선택된 채로 열려 바로 쓰면 바뀐다</param>
        /// <param name="maxLength">최대 글자 수</param>
        public BlueprintNameDialog(string defaultName, int maxLength)
        {
            Text = "도면 저장";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(DIALOG_WIDTH, DIALOG_HEIGHT);
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;

            Label label = new Label { Text = "도면 이름", AutoSize = true, Location = new Point(MARGIN, MARGIN) };
            _textBox = new TextBox { Text = defaultName, MaxLength = maxLength, Location = new Point(MARGIN, 36), Width = DIALOG_WIDTH - MARGIN * 2 };
            Button save = new Button { Text = "저장", DialogResult = DialogResult.OK, Location = new Point(DIALOG_WIDTH - MARGIN - 160, 70), Width = 76 };
            Button cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel, Location = new Point(DIALOG_WIDTH - MARGIN - 76, 70), Width = 76 };

            Controls.AddRange(new Control[] { label, _textBox, save, cancel });
            AcceptButton = save;
            CancelButton = cancel;
        }
    }
}
