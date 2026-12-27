#!/usr/bin/env bash
# Create the three lab VMs (DC01, SQL1, SQL2) with VBoxManage.
# Host: x86-64 Linux, Intel Mac, or Windows (Git Bash). Apple Silicon is NOT supported.
#
# Usage:  ISO=/path/to/WindowsServer2022.iso ./create-vms.sh [--dry-run]
# Rollback: VBoxManage unregistervm <name> --delete
set -euo pipefail

DRY_RUN=0
[[ "${1:-}" == "--dry-run" ]] && DRY_RUN=1
: "${ISO:?set ISO=/path/to/windows-server.iso}"
VM_DIR="${VM_DIR:-$HOME/VirtualBox VMs}"
# Linux: vboxnet0. Windows: "VirtualBox Host-Only Ethernet Adapter".
HOSTONLY_IF="${HOSTONLY_IF:-vboxnet0}"

case "$(uname -m)" in
    arm64 | aarch64)
        echo "WARNING: x64 Windows Server cannot run on an ARM host." >&2
        ((DRY_RUN)) || exit 1
        ;;
esac

vbox() {
    if ((DRY_RUN)); then printf 'VBoxManage'; printf ' %q' "$@"; printf '\n'; else VBoxManage "$@"; fi
}

create_vm() {  # name memory_mb cpus os_disk_mb data_disk_mb
    local name="$1" mem="$2" cpus="$3" os_mb="$4" data_mb="$5"
    if ((!DRY_RUN)) && VBoxManage showvminfo "$name" >/dev/null 2>&1; then
        echo "skip: $name already exists"
        return 0
    fi
    vbox createvm --name "$name" --ostype Windows2022_64 --basefolder "$VM_DIR" --register
    vbox modifyvm "$name" --memory "$mem" --cpus "$cpus" --ioapic on \
        --graphicscontroller vboxsvga --vram 128 \
        --nic1 hostonly --host-only-adapter1 "$HOSTONLY_IF" --nic-type1 82540EM \
        --nic2 nat --nic-type2 82540EM \
        --boot1 dvd --boot2 disk
    vbox storagectl "$name" --name SATA --add sata --controller IntelAhci --portcount 4
    vbox createmedium disk --filename "$VM_DIR/$name/$name-os.vdi" --size "$os_mb"
    vbox storageattach "$name" --storagectl SATA --port 0 --device 0 --type hdd --medium "$VM_DIR/$name/$name-os.vdi"
    if ((data_mb > 0)); then
        vbox createmedium disk --filename "$VM_DIR/$name/$name-data.vdi" --size "$data_mb"
        vbox storageattach "$name" --storagectl SATA --port 1 --device 0 --type hdd --medium "$VM_DIR/$name/$name-data.vdi"
    fi
    vbox storageattach "$name" --storagectl SATA --port 2 --device 0 --type dvddrive --medium "$ISO"
}

create_vm DC01 3072 2 51200 0
create_vm SQL1 6144 2 61440 40960
create_vm SQL2 6144 2 61440 40960
