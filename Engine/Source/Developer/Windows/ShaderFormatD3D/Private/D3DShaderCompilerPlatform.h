// Copyright Epic Games, Inc. All Rights Reserved.
// Use of this file is governed by the Unreal Engine End User License Agreement in LICENSE.txt (https://www.unrealengine.com/eula), unless a custom license from Epic governs your use.

#pragma once

/*
 * Includes the D3D12 shader reflection and DXC headers.
 *
 * On Windows they come from the Windows SDK and the Agility SDK. On other hosts, which only compile shaders with DXC, they
 * come from the DirectX-Headers that DXC is built with, on top of DXC's adapter for the Windows types.
 */

#include "CoreTypes.h"

#if PLATFORM_WINDOWS

// Disable macro redefinition warning for compatibility with Windows SDK 8+
#pragma warning(push)
#pragma warning(disable : 4005)	// macro redefinition

#include "Windows/AllowWindowsPlatformTypes.h"
	#include <D3D12.h>
	#include <D3Dcompiler.h>
	#include <d3d11Shader.h>
	#include "amd_ags.h"
#include "Windows/HideWindowsPlatformTypes.h"
#undef DrawText

#pragma warning(pop)

#include <dxc/dxcapi.h>
#include <dxc/Support/dxcapi.use.h>
#include <dxc/Support/ErrorCodes.h>
#include <dxc/DXIL/DxilConstants.h>
#include <d3d12shader.h>

#else // PLATFORM_WINDOWS

THIRD_PARTY_INCLUDES_START
	#include <dlfcn.h>
	#include <dxc/WinAdapter.h>
	#include <dxc/dxcapi.h>
	#include <dxc/Support/dxcapi.use.h>
	#include <dxc/Support/ErrorCodes.h>
	#include <dxc/DXIL/DxilConstants.h>
	#include <dxc/Support/D3DReflection.h>
THIRD_PARTY_INCLUDES_END

// From d3d12.h, which needs more of the Windows SDK than DXC's adapter provides.
#define D3D12_COMMONSHADER_INPUT_RESOURCE_SLOT_COUNT			( 128 )
#define D3D12_COMMONSHADER_SAMPLER_REGISTER_COUNT				( 16 )
#define D3D12_MAX_SHADER_VISIBLE_DESCRIPTOR_HEAP_SIZE_TIER_2	( 1000000 )
#define D3D12_MAX_SHADER_VISIBLE_SAMPLER_HEAP_SIZE				( 2048 )

// From amd_ags.h, which includes the Windows D3D headers.
static constexpr unsigned int AGS_DX12_SHADER_INTRINSICS_SPACE_ID = 0x7FFF0ADE;

#endif // PLATFORM_WINDOWS
