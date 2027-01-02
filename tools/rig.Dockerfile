# What PEAK needs around it for tools/rig.py: gamescope, X and the libraries Proton loads. The NVIDIA driver, Steam,
# Proton and the game are mounted from the host at each run, so no account data and no driver version is in the image.
FROM registry.fedoraproject.org/fedora:46@sha256:b3a8fa88d95bc49e1d8752411d5e2f62743fd2c07ae70478936b51b3a88a4f88
RUN dnf -y -q install --setopt=install_weak_deps=False gamescope python3 xorg-x11-server-Xwayland \
    vulkan-loader vulkan-loader.i686 mesa-vulkan-drivers mesa-libGL mesa-libEGL freetype freetype.i686 fontconfig \
    libXcursor libXi libXrandr libXcomposite libXext libXfixes libXxf86vm libXrender libXinerama gnutls \
    pulseaudio-libs alsa-lib libunwind lsof hostname procps-ng xz cabextract \
    glibc.i686 libgcc.i686 libstdc++ libstdc++.i686 && dnf clean all
