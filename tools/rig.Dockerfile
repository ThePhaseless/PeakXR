# What PEAK needs around it for tools/rig.py: gamescope, X and the libraries Proton loads. The NVIDIA driver, Steam,
# Proton and the game are mounted from the host at each run, so no account data and no driver version is in the image.
FROM registry.fedoraproject.org/fedora:44@sha256:e1afb06c0420343a45578049df3082360d0b1ca5e31f320d4bef3a4697f76aca
RUN dnf -y -q install --setopt=install_weak_deps=False gamescope python3 xorg-x11-server-Xwayland \
    vulkan-loader vulkan-loader.i686 mesa-vulkan-drivers mesa-libGL mesa-libEGL freetype freetype.i686 fontconfig \
    libXcursor libXi libXrandr libXcomposite libXext libXfixes libXxf86vm libXrender libXinerama gnutls \
    pulseaudio-libs alsa-lib libunwind lsof hostname procps-ng xz cabextract \
    glibc.i686 libgcc.i686 libstdc++ libstdc++.i686 && dnf clean all
