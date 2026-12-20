// Build on a Windows SDK developer host. This program only emits SDK constants.
#include <windows.h>
#include <mmsystem.h>
#include <mmddk.h>
#include <stdio.h>
#if !defined(_WIN64) || !defined(_M_X64) || defined(_M_ARM64EC)
#error Requires a 64-bit Windows compiler
#endif
#if !defined(DRV_QUERYDEVICEINTERFACESIZE) || !defined(DRV_QUERYDEVICEINTERFACE)
#error Windows SDK wave device interface messages unavailable
#endif
#if DRV_QUERYDEVICEINTERFACESIZE == DRV_QUERYDEVICEINTERFACE || !DRV_QUERYDEVICEINTERFACESIZE || !DRV_QUERYDEVICEINTERFACE
#error Invalid device interface messages
#endif
int main(void) {
    if (printf("SIZE=%u\nPATH=%u\n",
        (unsigned)DRV_QUERYDEVICEINTERFACESIZE, (unsigned)DRV_QUERYDEVICEINTERFACE) < 0 || fflush(stdout) != 0) return 1;
    return 0;
}

