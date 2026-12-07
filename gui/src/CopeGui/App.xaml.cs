using System.Windows;                 // Application, StartupEventArgs 등 WPF 핵심 타입

namespace CopeGui;                    // csproj의 RootNamespace, XAML의 x:Class와 일치

// App.xaml과 짝을 이루는 코드 비하인드 (partial = XAML 컴파일 결과와 합쳐짐)
public partial class App : Application
{
    // 앱 시작 시 1번 호출되는 가상 메서드 — 전역 초기화를 넣는 자리
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);            // 기본 동작 실행 → StartupUri(MainWindow) 생성

        // UI 스레드에서 처리되지 않은 예외를 잡는 전역 이벤트 핸들러 등록 (+= 가 "구독")
        DispatcherUnhandledException += (sender, args) =>
        {
            MessageBox.Show(args.Exception.Message, "처리되지 않은 오류"); // 사용자에게 오류 표시
            args.Handled = true;      // "처리했음" 표시 → 앱이 강제 종료되지 않음
        };
    }
}
