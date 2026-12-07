#include "cope/core.h"

extern "C" COPE_API const char* cope_version(void)
{
    return "0.1.0";
}

extern "C" COPE_API void cope_grayscale_bgra(unsigned char* p, int length)
{
    for (int i = 0; i + 3 < length; i += 4) // 숫자 4자리(파랑, 초록, 빨강, 투명도) = 점 1개
    {
        // 사람 눈 기준 밝기 계산 (MainWindow.xaml.cs의 ToGrayscale과 똑같은 식)
        unsigned char y = (unsigned char)(0.114 * p[i] + 0.587 * p[i + 1] + 0.299 * p[i+2]);
        p[i] = p[i + 1] = p[i+2] = y; // 빌린 목록의 숫자를 직접 고침
    }
}