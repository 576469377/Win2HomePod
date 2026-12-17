#include "PortCls/Inc/RenderClock.h"

// Compile-time tests only. This object is never linked into the driver.
constexpr bool AccurateClock(unsigned long rate)
{
    unsigned long remainder = 0;
    unsigned long bytes = 0;
    for (unsigned long ms = 0; ms < 1000; ++ms) {
        const auto delta = RenderClock::Bytes(rate, 1, remainder);
        if (delta % 4 != 0 || remainder >= 1000) return false;
        bytes += delta;
        if (bytes / 4 != rate * (ms + 1) / 1000) return false;
    }
    return bytes == rate * 4 && remainder == 0;
}

constexpr bool DelayedCallback()
{
    unsigned long remainder = 0;
    auto first = RenderClock::Bytes(44100, 3, remainder);
    auto last = RenderClock::Bytes(44100, 59997, remainder);
    return first + last == 44100 * 60 * 4 && remainder == 0;
}

static_assert(AccurateClock(44100));
static_assert(AccurateClock(48000));
static_assert(DelayedCallback());
