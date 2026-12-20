using System;

namespace UiText2
{
    /// <summary>대화상자 버튼 구성.</summary>
    public enum UiDialogButtons
    {
        Ok,        // [확인]
        OkCancel,  // [확인] [취소]
        YesNo      // [예] [아니오]
    }

    /// <summary>
    /// 대화상자 결과. 창의 닫기(X)는 버튼 구성에 따라 OkCancel → Cancel, YesNo → No, Ok → None.
    /// </summary>
    public enum UiDialogResult
    {
        None,
        Ok,
        Cancel,
        Yes,
        No
    }

    /// <summary>
    /// 메시지 한 줄 + 버튼들로 된 확인 창. 화면 가운데에 모달로 뜨고, 결과를 콜백으로 돌려준다.
    /// 사용: MessageDialog.Show(ui, "확인", "삭제할까요?", UiDialogButtons.YesNo, r => { ... });
    /// 모달이므로 아래 레이어는 입력을 받지 못하고, 닫기 처리는 다음 프레임에 이루어진다.
    /// </summary>
    public class MessageDialog : Window
    {
        // ── 상수 ──
        private const float DIALOG_HEIGHT = 0.17f;     // 창 전체 높이 (화면 높이 대비, 타이틀바 포함)
        private const float MIN_WIDTH = 0.26f;         // 최소 너비 (화면 너비 대비)
        private const float MAX_WIDTH = 0.90f;         // 최대 너비 (화면 너비 대비)
        private const float MESSAGE_FILL = 0.90f;      // 메시지 폭이 창 폭에서 차지하는 비율
        private const float MESSAGE_ROW_Y = 0.12f;     // 메시지 줄 위치 (본문 기준)
        private const float MESSAGE_ROW_H = 0.30f;     // 메시지 줄 높이 (본문 기준)
        private const float MESSAGE_TEXT_RATIO = 0.55f; // 메시지 글자 높이 / 메시지 줄 높이
        private const float BUTTON_ROW_Y = 0.58f;      // 버튼 줄 위치 (본문 기준)
        private const float BUTTON_ROW_H = 0.32f;      // 버튼 줄 높이 (본문 기준)
        private const float BUTTON_WIDTH = 0.09f;      // 버튼 너비 (화면 너비 대비)
        private const float BUTTON_GAP = 0.015f;       // 버튼 사이 간격 (화면 너비 대비)

        // ── 멤버변수 ──
        private static int _serial;                    // 대화상자 이름 번호
        private readonly Action<UiDialogResult> _onResult;   // 결과 콜백 (null 가능)
        private readonly UiDialogResult _closeResult;  // 닫기(X)를 눌렀을 때의 결과
        private readonly UiDialogResult _acceptResult;   // Enter 를 눌렀을 때의 결과 (첫 번째 버튼: Ok 또는 Yes)
        private UiRoot _owner;                         // 모달을 연 UiRoot
        private bool _finished;                        // 결과를 이미 냈는가 (콜백은 한 번만)

        // ── 생성자 ──

        private MessageDialog(string name, string title, string message, UiDialogButtons buttons,
            Action<UiDialogResult> onResult)
            : base(name, title)
        {
            _onResult = onResult;
            _closeResult = GetCloseResult(buttons);
            string text = message ?? string.Empty;

            // 메시지 줄: 글자 폭을 재서 창 너비를 정한다
            float contentH = DIALOG_HEIGHT - TITLE_HEIGHT;                       // 본문 높이 (화면)
            float messageH = MESSAGE_ROW_H * contentH;                           // 메시지 줄 높이 (화면)
            float fontSize = (float)(MESSAGE_TEXT_RATIO / TextMeshCreator.LINE_HEIGHT);
            TextControl messageText = Content.AddText("message", text, 0f, MESSAGE_ROW_Y, 1f, MESSAGE_ROW_H,
                Math.Max(32, text.Length), fontSize);
            messageText.HAlign = UiHAlign.Center;
            messageText.VAlign = UiVAlign.Middle;

            float width = messageText.MeasureWidth(messageH) / MESSAGE_FILL;
            if (width < MIN_WIDTH) width = MIN_WIDTH;
            if (width > MAX_WIDTH) width = MAX_WIDTH;

            // 화면 가운데 (부모는 화면 전체인 Overlay)
            Bounds = new Rect((1f - width) * 0.5f, (1f - DIALOG_HEIGHT) * 0.5f, width, DIALOG_HEIGHT);

            // 버튼 줄: 가운데 정렬
            string[] labels;
            UiDialogResult[] results;
            switch (buttons)
            {
                case UiDialogButtons.OkCancel:
                    labels = new[] { "확인(Enter)", "취소(Esc)" };
                    results = new[] { UiDialogResult.Ok, UiDialogResult.Cancel };
                    break;
                case UiDialogButtons.YesNo:
                    labels = new[] { "예(Enter)", "아니오(Esc)" };
                    results = new[] { UiDialogResult.Yes, UiDialogResult.No };
                    break;
                default:
                    labels = new[] { "확인(Enter)" };
                    results = new[] { UiDialogResult.Ok };
                    break;
            }

            _acceptResult = results[0];

            int n = labels.Length;
            float total = n * BUTTON_WIDTH + (n - 1) * BUTTON_GAP;   // 버튼 줄 전체 폭 (화면)
            float startX = (width - total) * 0.5f;                   // 창 안 시작 위치 (화면)

            for (int i = 0; i < n; i++)
            {
                float left = startX + i * (BUTTON_WIDTH + BUTTON_GAP);
                Rect r = new Rect(left / width, BUTTON_ROW_Y, BUTTON_WIDTH / width, BUTTON_ROW_H);
                Button button = Content.AddButton("btn" + i, r, labels[i]);

                UiDialogResult result = results[i];
                button.Click += b => Finish(result);
            }

            // 창의 닫기(X)
            Closed += w => Finish(_closeResult);
        }

        // ── 공개함수 ──

        /// <summary>Enter 키 처리: 첫 번째 버튼(확인/예)을 누른 것과 같다.</summary>
        public void Accept()
        {
            Finish(_acceptResult);
        }

        /// <summary>Esc 키 처리: 창의 닫기(X)와 같다. YesNo → 아니오, OkCancel → 취소, Ok → None.</summary>
        public void Cancel()
        {
            Finish(_closeResult);
        }

        // ── 비공개함수 ──

        /// <summary>결과를 한 번만 내고 모달을 닫은 뒤 콜백을 부른다.</summary>
        private void Finish(UiDialogResult result)
        {
            if (_finished) return;
            _finished = true;

            UiRoot owner = _owner;
            if (owner != null)
                owner.CloseModal(this);

            Action<UiDialogResult> callback = _onResult;
            if (callback != null)
                callback(result);
        }

        // ── 정적함수 ──

        /// <summary>
        /// 대화상자를 만들어 화면 가운데에 모달로 띄운다. 버튼(또는 X)을 누르면 모달을 닫고 onResult 를 부른다.
        /// 모달이 열려 있는 동안 UI 모드는 자동으로 유지된다(호스트가 처리).
        /// </summary>
        public static MessageDialog Show(UiRoot ui, string title, string message,
            UiDialogButtons buttons, Action<UiDialogResult> onResult)
        {
            if (ui == null) throw new ArgumentNullException("ui");

            MessageDialog dialog = new MessageDialog("messageDialog" + (++_serial), title, message, buttons, onResult);
            dialog._owner = ui;
            ui.ShowModal(dialog);
            return dialog;
        }

        /// <summary>창의 닫기(X)를 눌렀을 때의 결과를 버튼 구성에서 정한다.</summary>
        private static UiDialogResult GetCloseResult(UiDialogButtons buttons)
        {
            switch (buttons)
            {
                case UiDialogButtons.OkCancel: return UiDialogResult.Cancel;
                case UiDialogButtons.YesNo: return UiDialogResult.No;
                default: return UiDialogResult.None;
            }
        }
    }
}