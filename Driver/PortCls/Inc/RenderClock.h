// Copyright (c) 2026 Win2HomePod contributors. MS-PL, see ../LICENSE.
#pragma once

namespace RenderClock
{
    // Progress in whole stereo PCM frames, even at 44.1 frames per millisecond.
    // The remainder is measured in thousandths of a frame.
    constexpr unsigned long Bytes(unsigned long rate, unsigned long milliseconds,
                               unsigned long& remainder)
    {
        const unsigned long long scaled = static_cast<unsigned long long>(rate) * milliseconds + remainder;
        remainder = static_cast<unsigned long>(scaled % 1000);
        return static_cast<unsigned long>(scaled / 1000) * 4;
    }
}
