#pragma once

#include <cstdint>

namespace radio {

enum class Role : int { Offline = 0, Host = 1, Guest = 2, Unknown = 3 };

// Install after MH_Initialize, before the caller's MH_EnableHook(MH_ALL_HOOKS).
bool steam_install();

// The following functions and the packet callback belong to the game thread.
// Disabled frames still track membership; they do not send or accept messages.
void steam_frame(bool enabled); // Refresh membership, no packet delivery.
void steam_receive(); // Drain only after the application has reset changed roles.
Role steam_role();
uint64_t steam_host(); // Local ID when hosting; zero if not established.
uint32_t steam_peer_count(); // Admitted active peers in current roster.
bool steam_send(uint64_t user, const void* data, int bytes);

// Implemented by the application. The payload is borrowed for this call only.
void on_packet(uint64_t from, const void* data, int bytes);
void on_disconnect(uint64_t peer); // Also called on same-user handle replacement.

} // namespace radio
