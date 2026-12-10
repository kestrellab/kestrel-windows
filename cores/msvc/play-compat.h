/* Play!'s Framework asks WINAPI_FAMILY_ONE_PARTITION whether it is a Windows Store app. Current Windows SDKs no longer
   define that macro; a desktop DLL is never a Store app, so the answer is no. Force-included by build-core-msvc.ps1. */
#pragma once
#include <winapifamily.h>
#ifndef WINAPI_FAMILY_ONE_PARTITION
#define WINAPI_FAMILY_ONE_PARTITION(set, partition) 0
#endif
