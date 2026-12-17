# One spec for all five apps. It packages a tree build-rpm.sh has already staged (a Native AOT
# publish plus the desktop entry, AppStream metadata and icons): it builds nothing itself,
# because the build needs the .NET SDK and NuGet, which rpmbuild has no business reaching for.
# build-rpm.sh defines every macro below with --define; see it for what each app sets.

Name:           %{app_pkg}
Version:        %{app_version}
Release:        %{app_release}%{?dist}
Summary:        %{app_summary}
License:        MPL-2.0
URL:            https://github.com/fredrikhu/hultui
# The publish is for linux-x64 only.
ExclusiveArch:  x86_64

# What the bundled native libraries need from the system is found by RPM in them, but SDL loads
# its display and graphics libraries at run time, where RPM can't see them.
Requires:       libwayland-client.so.0()(64bit)
Requires:       libxkbcommon.so.0()(64bit)
Requires:       libEGL.so.1()(64bit)
Requires:       libvulkan.so.1()(64bit)
# And .NET loads ICU (text, cultures) and OpenSSL (HTTPS) the same way.
Requires:       libicu
Requires:       openssl-libs
%{?app_requires:Requires: %{app_requires}}
%{?app_requires2:Requires: %{app_requires2}}
%{?app_recommends:Recommends: %{app_recommends}}
%{?app_recommends2:Recommends: %{app_recommends2}}

# A Native AOT build: nothing to split into a debuginfo package (the publish keeps its own
# symbols, which are not shipped).
%global debug_package %{nil}
# The libraries under the app's own folder (SDL3, Skia, HarfBuzz) are private to it: never offer
# them to other packages, which would then pull in this app to get an SDL.
%global __provides_exclude_from ^%{_libdir}/%{name}/.*$
# The five apps bundle byte-identical copies of those libraries, so their build ids are the
# same: links under /usr/lib/.build-id would make any two of the apps conflict on install.
%global _build_id_links none
# No %%changelog to date the build by: the release notes live on GitHub.
%global source_date_epoch_from_changelog 0

%description
%{app_description}

%install
cp -a %{app_stage}/. %{buildroot}/

%files
%license %{_datadir}/licenses/%{name}/LICENSE
%{_bindir}/%{app_command}
%{?app_command2:%{_bindir}/%{app_command2}}
%{_libdir}/%{name}/
%{_datadir}/applications/%{app_id}.desktop
%{_datadir}/metainfo/%{app_id}.metainfo.xml
%{_datadir}/icons/hicolor/*/apps/%{app_id}.png
