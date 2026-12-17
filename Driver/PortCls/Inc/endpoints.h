/*++

Copyright (c) Microsoft Corporation All Rights Reserved

Module Name:

    endpoints.h

Abstract:

    Node and Pin numbers and other common definitions for Win2HomePod.
--*/

#ifndef _WIN2HOMEPOD_ENDPOINTS_H_
#define _WIN2HOMEPOD_ENDPOINTS_H_

// Wave pins - no mix, no offload
enum
{
    KSPIN_WAVE_RENDER3_SINK_SYSTEM = 0,
    KSPIN_WAVE_RENDER3_SOURCE
};

// Wave pins - offloading is NOT supported.
enum
{
    KSPIN_WAVE_RENDER2_SINK_SYSTEM = 0,
    KSPIN_WAVE_RENDER2_SINK_LOOPBACK,
    KSPIN_WAVE_RENDER2_SOURCE
};

// Wave Topology nodes - offloading is NOT supported.
enum
{
    KSNODE_WAVE_SUM = 0,
    KSNODE_WAVE_VOLUME,
    KSNODE_WAVE_MUTE,
    KSNODE_WAVE_PEAKMETER
};

// Topology pins.
enum
{
    KSPIN_TOPO_WAVEOUT_SOURCE = 0,
    KSPIN_TOPO_LINEOUT_DEST,
};

// Reserved by the shared PortCls stream bookkeeping.
enum { KSPIN_WAVEIN_HOST = 1 };

// data format attribute range definitions.
static
KSATTRIBUTE PinDataRangeSignalProcessingModeAttribute =
{
    sizeof(KSATTRIBUTE),
    0,
    STATICGUIDOF(KSATTRIBUTEID_AUDIOSIGNALPROCESSING_MODE),
};

static
PKSATTRIBUTE PinDataRangeAttributes[] =
{
    &PinDataRangeSignalProcessingModeAttribute,
};

static
KSATTRIBUTE_LIST PinDataRangeAttributeList =
{
    ARRAYSIZE(PinDataRangeAttributes),
    PinDataRangeAttributes,
};

#endif // _WIN2HOMEPOD_ENDPOINTS_H_
