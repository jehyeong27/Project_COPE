using System.Windows;                          // Window, RoutedEventArgs, Visibility, MessageBox
using System.Windows.Input;                    // MouseButtonEventArgs, MouseEventArgs, MouseWheelEventArgs
using System.Windows.Media;                    // Colors, PixelFormats, Brushes
using System.Windows.Media.Imaging;            // BitmapImage, BitmapSource, FormatConvertedBitmap
using System.Windows.Media.Media3D;            // MeshGeometry3D, GeometryModel3D, Point3D, 회전 변환
using Microsoft.Win32;                         // OpenFileDialog (파일 열기 대화상자)
using System.Runtime.InteropServices;

namespace CopeGui;

// MainWindow.xaml(모양)과 합쳐지는 partial 클래스(동작).
// XAML에서 x:Name을 붙인 컨트롤(LoadButton, ImageView…)은 여기서 같은 이름의 필드로 바로 쓸 수 있다.
public partial class MainWindow : Window
{
    [DllImport("cope_core.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void cope_grayscale_bgra(byte[] pixels, int length);
    // ===== 상태(State) =====
    // 이벤트 기반 프로그램은 "이벤트 사이에 기억해야 할 것"을 필드로 들고 있다.
    private enum ViewMode { None, Image, Mesh }        // 지금 무엇을 보여주고 있는지
    private ViewMode _mode = ViewMode.None;            // 초기 상태: 아무것도 없음
    private BitmapSource? _image;                      // 현재 표시 중인 이미지 데이터
    private MeshData? _mesh;                           // 현재 표시 중인 메쉬 데이터 (UI와 무관한 순수 데이터)

    // 3D 회전용 변환 객체. 각도를 바꾸면 WPF가 알아서 다시 그린다 (속성 변경 → 자동 렌더링)
    private readonly AxisAngleRotation3D _yaw = new(new Vector3D(0, 1, 0), 0);    // Y축(좌우) 회전
    private readonly AxisAngleRotation3D _pitch = new(new Vector3D(1, 0, 0), 0);  // X축(상하) 회전
    private Point _lastMouse;                          // 드래그 중 직전 마우스 위치

    // 생성자: 창 객체가 만들어질 때 1번 실행
    public MainWindow()
    {
        InitializeComponent();                         // ★ XAML을 읽어 컨트롤 트리를 생성하고 Click="…" 이벤트를 연결
                                                       //   이 호출 전에는 LoadButton 등이 아직 null이다

        // 회전 두 개를 묶어서 메쉬 비주얼의 Transform으로 지정 (한 번만 연결해두면 각도만 바꾸면 됨)
        var group = new Transform3DGroup();
        group.Children.Add(new RotateTransform3D(_pitch));
        group.Children.Add(new RotateTransform3D(_yaw));
        MeshVisual.Transform = group;

        // 이벤트는 XAML 말고 코드로도 구독할 수 있다 (+= 연산자). 창이 화면에 다 그려진 직후 발생
        Loaded += (_, _) => StatusText.Text = "준비 — [불러오기]를 눌러 파일을 선택하세요";
    }

    // =====================================================================
    //  이벤트 핸들러 ① : [불러오기] 버튼 클릭
    //  시그니처 (object sender, RoutedEventArgs e) 는 WPF 이벤트 핸들러의 표준 형태
    //   - sender : 이벤트를 발생시킨 객체 (여기선 LoadButton)
    //   - e      : 이벤트 부가 정보 (라우팅 정보, Handled 플래그 등)
    // =====================================================================
    private void LoadButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog                // 윈도우 표준 파일 열기 창
        {
            Title = "이미지 또는 3D 메쉬 열기",
            Filter = "지원 파일|*.png;*.jpg;*.jpeg;*.bmp;*.obj;*.stl|" +   // "표시이름|패턴" 쌍의 나열
                     "이미지|*.png;*.jpg;*.jpeg;*.bmp|" +
                     "3D 메쉬|*.obj;*.stl",
        };

        if (dialog.ShowDialog(this) != true) return;   // 모달 대화상자: 닫힐 때까지 여기서 대기. 취소하면 종료

        string path = dialog.FileName;                 // 사용자가 고른 파일 경로
        try
        {
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            if (ext is ".obj" or ".stl")               // 확장자로 2D/3D 분기
                ShowMesh(MeshData.Load(path));
            else
                ShowImage(LoadBitmap(path));

            Title = $"COPE Viewer — {System.IO.Path.GetFileName(path)}";   // 창 제목에 파일명 표시
            StatusText.Text = $"불러옴: {path}";
        }
        catch (Exception ex)                           // 파일 손상/형식 오류 등은 앱을 죽이지 말고 알려준다
        {
            MessageBox.Show(this, ex.Message, "불러오기 실패", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // =====================================================================
    //  이벤트 핸들러 ② : [처리하기] 버튼 클릭
    //  async void : 이벤트 핸들러에서만 허용되는 비동기 형태.
    //  무거운 계산을 백그라운드로 보내 UI 스레드(=이벤트 루프)를 막지 않는 것이 핵심.
    // =====================================================================
    private async void ProcessButton_Click(object sender, RoutedEventArgs e)
    {
        SetBusy(true, "처리 중…");                     // 작업 중엔 버튼을 잠가 중복 클릭 방지
        try
        {
            if (_mode == ViewMode.Image && _image != null)
            {
                // ① UI 스레드: WPF 객체에서 원시 픽셀(byte[])만 뽑아낸다
                var src = new FormatConvertedBitmap(_image, PixelFormats.Bgra32, null, 0);  // 포맷을 BGRA 32bit로 통일
                int w = src.PixelWidth, h = src.PixelHeight, stride = w * 4;                 // stride = 한 줄의 바이트 수
                byte[] pixels = new byte[h * stride];
                src.CopyPixels(pixels, stride, 0);

                // ② 백그라운드 스레드: 순수 계산만 (WPF 객체 접근 금지!)
                await Task.Run(() => cope_grayscale_bgra(pixels, pixels.Length));// core.cpp 함수가 일함

                // ③ await 이후엔 자동으로 UI 스레드로 돌아와 있으므로 컨트롤을 만져도 안전
                ShowImage(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, stride));
                StatusText.Text = "처리 완료: 흑백 변환";
            }
            else if (_mode == ViewMode.Mesh && _mesh != null)
            {
                MeshData input = _mesh;                                   // 람다에 넘길 지역 복사본
                MeshData smoothed = await Task.Run(() => input.Smooth()); // 스무딩은 백그라운드에서
                ShowMesh(smoothed, keepRotation: true);                   // 결과 표시 (보던 각도 유지)
                StatusText.Text = $"처리 완료: 라플라시안 스무딩 (정점 {smoothed.Positions.Count:N0}개)";
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "처리 실패", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusText.Text = "처리 실패";
        }
        finally
        {
            SetBusy(false);                            // 성공/실패와 무관하게 버튼 잠금 해제
        }
    }

    // =====================================================================
    //  이벤트 핸들러 ③ : 3D 뷰 마우스 조작 (드래그 회전 + 휠 줌)
    //  "누름 → 이동 → 뗌" 세 이벤트가 상태(_lastMouse, 마우스 캡처)를 공유하며 협력하는 패턴
    // =====================================================================
    private void MeshHost_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _lastMouse = e.GetPosition(MeshHost);          // 드래그 시작점 기록
        MeshHost.CaptureMouse();                       // 마우스가 창 밖으로 나가도 이 컨트롤이 이벤트를 계속 받도록 "캡처"
    }

    private void MeshHost_MouseMove(object sender, MouseEventArgs e)
    {
        if (!MeshHost.IsMouseCaptured) return;         // 버튼을 누른 상태(=캡처 중)일 때만 회전
        Point p = e.GetPosition(MeshHost);
        _yaw.Angle += (p.X - _lastMouse.X) * 0.5;      // 가로 이동량 → 좌우 회전
        _pitch.Angle += (p.Y - _lastMouse.Y) * 0.5;    // 세로 이동량 → 상하 회전
        _lastMouse = p;                                // 다음 MouseMove를 위해 갱신
    }

    private void MeshHost_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        MeshHost.ReleaseMouseCapture();                // 캡처 해제 → 드래그 종료
    }

    private void MeshHost_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        Point3D pos = Camera.Position;
        double z = pos.Z * (e.Delta > 0 ? 0.9 : 1.1);  // 휠 위 = 가까이, 아래 = 멀리
        Camera.Position = new Point3D(pos.X, pos.Y, Math.Clamp(z, 0.5, 20));   // 너무 가깝거나 멀어지지 않게 제한
        e.Handled = true;                              // "내가 처리했다" → 부모 컨트롤로 이벤트가 더 올라가지(버블링) 않음
    }

    // =====================================================================
    //  화면 갱신 헬퍼들 (이벤트 핸들러가 호출하는 일반 메서드)
    // =====================================================================

    // 이미지를 표시하고 뷰 모드를 전환
    private void ShowImage(BitmapSource bitmap)
    {
        _image = bitmap;                               // 상태 갱신
        _mesh = null;
        _mode = ViewMode.Image;
        ImageView.Source = bitmap;                     // Image 컨트롤에 데이터 연결 → 즉시 화면에 반영
        UpdateVisibility();
    }

    // MeshData(순수 데이터) → WPF 3D 객체로 변환해서 표시
    private void ShowMesh(MeshData mesh, bool keepRotation = false)
    {
        var geometry = new MeshGeometry3D();           // WPF가 이해하는 메쉬 형식
        foreach (var v in mesh.Positions)
            geometry.Positions.Add(new Point3D(v.X, v.Y, v.Z));   // System.Numerics.Vector3 → Point3D
        foreach (int i in mesh.Indices)
            geometry.TriangleIndices.Add(i);           // Normals를 비워두면 WPF가 자동 계산

        var material = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x6C, 0xA0, 0xDC)));   // 앞면 재질(파란 톤)
        MeshVisual.Content = new GeometryModel3D(geometry, material)
        {
            BackMaterial = new DiffuseMaterial(Brushes.Gray)      // 뒷면도 보이게 (면 방향이 뒤집힌 파일 대비)
        };

        if (!keepRotation) { _yaw.Angle = 0; _pitch.Angle = 0; Camera.Position = new Point3D(0, 0, 3); }   // 새 파일이면 시점 초기화

        _mesh = mesh;                                  // 상태 갱신
        _image = null;
        _mode = ViewMode.Mesh;
        UpdateVisibility();
    }

    // 현재 모드에 맞춰 어떤 뷰어를 보일지 결정 (상태 → 화면, 한 곳에서만 처리)
    private void UpdateVisibility()
    {
        PlaceholderText.Visibility = _mode == ViewMode.None  ? Visibility.Visible : Visibility.Collapsed;
        ImageView.Visibility       = _mode == ViewMode.Image ? Visibility.Visible : Visibility.Collapsed;
        MeshHost.Visibility        = _mode == ViewMode.Mesh  ? Visibility.Visible : Visibility.Collapsed;
        ProcessButton.IsEnabled    = _mode != ViewMode.None;   // 데이터가 있어야 [처리하기] 가능
    }

    // 작업 중 표시: 버튼 잠금 + 상태 문구
    private void SetBusy(bool busy, string? message = null)
    {
        LoadButton.IsEnabled = !busy;
        ProcessButton.IsEnabled = !busy && _mode != ViewMode.None;
        Cursor = busy ? Cursors.Wait : null;           // 모래시계 커서
        if (message != null) StatusText.Text = message;
    }

    // 파일 → BitmapImage. OnLoad로 즉시 다 읽어서 파일 잠금이 남지 않게 함
    private static BitmapSource LoadBitmap(string path)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();                               // 속성 설정 시작
        bmp.UriSource = new Uri(path);
        bmp.CacheOption = BitmapCacheOption.OnLoad;    // 로드 시점에 메모리로 전부 읽고 파일 핸들 닫기
        bmp.EndInit();                                 // 설정 끝 → 실제 디코딩
        bmp.Freeze();                                  // 불변(Freeze)으로 만들면 다른 스레드에서도 읽기 가능 + 성능 이점
        return bmp;
    }

    // 픽셀 배열을 흑백으로 (백그라운드 스레드에서 실행되는 순수 함수)
    private static void ToGrayscale(byte[] bgra)
    {
        for (int i = 0; i < bgra.Length; i += 4)       // 4바이트(B,G,R,A)씩 한 픽셀
        {
            byte y = (byte)(0.114 * bgra[i] + 0.587 * bgra[i + 1] + 0.299 * bgra[i + 2]);   // 사람 눈 감도 가중치(BT.601)
            bgra[i] = bgra[i + 1] = bgra[i + 2] = y;   // B=G=R → 회색. 알파(i+3)는 유지
        }
    }
}
