using System;
using Navi.Core.Util;
using static Check;

/// <summary>
/// Android's KernelVersionTest (d24b38f), case by case: `/proc/version` as kernels write it, the release and the build
/// date for Einstellungen → System (Util/KernelVersion.cs); and the system build dates Tizen may write (DateIn).
/// </summary>
static class KernelVersionChecks
{
    static void Run()
    {
        var k = KernelVersion.Parse(
            "Linux version 5.10.136-android12-9-00005-gf9a66cbe7091-ab9177899 (build-user@build-host) (Android (7284624, " +
            "based on r416183b) clang version 12.0.5 (https://android.googlesource.com/toolchain/llvm-project " +
            "c935d99d7cf2016289302412d708641d52d2f7ee), LLD 12.0.5 (/buildbot/src/android/llvm-toolchain/out/llvm-project/lld " +
            "c935d99d7cf2016289302412d708641d52d2f7ee)) #1 SMP PREEMPT Fri Oct 14 05:14:18 UTC 2022\n");
        Eq("5.10.136-android12-9-00005-gf9a66cbe7091-ab9177899", k?.Release, "kernel: AOSP's emulator, the release");
        Eq("5.10.136", k?.Version, "kernel: its version numbers");
        Eq(new DateTime(2022, 10, 14), k?.Built, "kernel: its build date");

        // Where the file is closed: the line from uname(2)'s release and version.
        k = KernelVersion.Parse("Linux version 5.10.136-android12-9-00005-gf9a66cbe7091-ab9177899 #1 SMP PREEMPT Fri Oct 14 05:14:18 UTC 2022");
        Eq("5.10.136", k?.Version, "kernel: from uname");
        Eq(new DateTime(2022, 10, 14), k?.Built, "kernel: from uname, the date");

        k = KernelVersion.Parse(
            "Linux version 4.9.269-g1e6b4e1c (android-build@abfarm-release-2004-0031) (Android (6443078 based on r383902) " +
            "clang version 11.0.1 (https://android.googlesource.com/toolchain/llvm-project b397f81060ce), LLD 11.0.1) " +
            "#1 SMP PREEMPT Tue Jun 6 03:01:50 UTC 2023");
        Eq("4.9.269", k?.Version, "kernel: Google TV's kind");
        Eq(new DateTime(2023, 6, 6), k?.Built, "kernel: Google TV's date");

        // A vendor's own time zone, and a compiler with a date of its own (20161124) before the stamp.
        k = KernelVersion.Parse(
            "Linux version 4.1.10 (abuild@builder) (gcc version 6.2.1 20161124 (Tizen/Linaro GCC 6.2-2018.08) ) " +
            "#1 SMP PREEMPT Wed Jan 16 21:18:26 KST 2019");
        Eq("4.1.10", k?.Release, "kernel: Samsung's kind, the release");
        Eq("4.1.10", k?.Version, "kernel: Samsung's kind, the version");
        Eq(new DateTime(2019, 1, 16), k?.Built, "kernel: KST taken as written");

        k = KernelVersion.Parse("Linux version 6.6.30+ (builder@host) (gcc 13.2.0) #2 SMP PREEMPT_DYNAMIC Mon Sep 9 10:00:00 +0200 2024");
        Eq("6.6.30", k?.Version, "kernel: a numeric zone");
        Eq(new DateTime(2024, 9, 9), k?.Built, "kernel: PREEMPT_DYNAMIC's date");

        k = KernelVersion.Parse(
            "Linux version 6.1.0-13-amd64 (debian-kernel@lists.debian.org) (gcc-12 (Debian 12.2.0-14) 12.2.0, GNU ld " +
            "(GNU Binutils for Debian) 2.40) #1 SMP PREEMPT_DYNAMIC Debian 6.1.55-1 (2023-09-29)");
        Eq("6.1.0", k?.Version, "kernel: Debian's");
        Eq(new DateTime(2023, 9, 29), k?.Built, "kernel: Debian's ISO date");

        k = KernelVersion.Parse("Linux version 4.4.0 (user@host) (gcc version 4.9) #3 SMP PREEMPT");
        Eq("4.4.0", k?.Release, "kernel: no date, the release");
        True(k != null && k.Built == null, "kernel: no date");
        True(KernelVersion.Parse("Linux version 4.4.0 (user@host) (gcc version 4.9 Fri Oct 14 05:14:18 UTC 2022)")?.Built == null,
            "kernel: a date before any build number is the compiler's, not the build's");

        True(KernelVersion.Parse("") == null, "kernel: an empty line");
        True(KernelVersion.Parse("Darwin Kernel Version 23.0.0") == null, "kernel: not Linux");

        // Tizen's system build date (`system/build.date`): whatever the TV writes, a date where one reads.
        Eq(new DateTime(2019, 1, 16), KernelVersion.DateIn("Wed Jan 16 21:18:26 KST 2019"), "build date: a stamp");
        Eq(new DateTime(2019, 1, 16), KernelVersion.DateIn("2019-01-16"), "build date: ISO");
        Eq(new DateTime(2019, 1, 16), KernelVersion.DateIn("2019.01.16"), "build date: dotted");
        Eq(new DateTime(2019, 1, 16), KernelVersion.DateIn("20190116.2128"), "build date: compact with the time");
        True(KernelVersion.DateIn("") == null && KernelVersion.DateIn("T-KTM2AKUC-1250.3") == null && KernelVersion.DateIn("2019.13.40") == null,
            "build date: none where nothing reads as a date");
    }
}
