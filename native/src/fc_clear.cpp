// SPDX-License-Identifier: GPL-3.0-or-later
// fc_clear.cpp -- the port's file cache, compiled UNCHANGED, plus the one thing mtb_reset
// needs from it: emptying it. Its statics are in an anonymous namespace, so the helper has to
// live in the same translation unit; including the .cpp is the way to add it without editing
// the port. Persistent (not in the rollback sections): mtb_reset calls mtb_fc_clear, which
// frees the cached files and leaves the containers as freshly constructed.
#include <pc/file_cache.cpp>

#include <new>

#include "mtb_internal.h"

extern "C" void mtb_fc_clear(void)
{
    // A fault inside the cache could have left its mutex locked by this thread. Nothing else
    // runs at reset time, so a fresh mutex replaces it rather than deadlocking the next load.
    if (!s_cacheMutex.try_lock()) {
        new (&s_cacheMutex) std::mutex();
    } else {
        s_cacheMutex.unlock();
    }
    std::unordered_map<std::string, CachedEntry>().swap(s_fileCache);
    std::list<std::string>().swap(s_lruList);
    s_totalCacheBytes = 0;
    s_maxCacheBytes = 0;
}

extern "C" size_t mtb_fc_bytes(void)
{
    return s_totalCacheBytes;
}
