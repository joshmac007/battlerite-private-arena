# Play Battlerite with a friend on Windows

This private arena has two seats. The first player controls Illaoi and the second controls Vesper. Each PC needs Steam's Battlerite build 25058153 and a copy of the same mod ZIP.

## Your friend's first install

1. Install Battlerite from Steam. Extract the entire mod ZIP outside the Steam game folder, on a drive with room for a second copy of the game.
2. Open **Install for friends.cmd**. Setup finds Battlerite in the Steam libraries or asks for its folder. A guest needs only the retail game and the ZIP.
3. When the host sends an invite, open **Join.cmd** and paste the entire invite, including `BR1@`. Join checks the host over UDP, compares the gameplay files and checks for a free seat before launching Battlerite.

## Start the room

On the modding PC, open **Host Illaoi vs Vesper.cmd**. Choose the network adapter your friend can reach if prompted. Once your game takes the first seat, the host window prints the invite. You can also copy it from **private/last-invite.txt**. Keep the host game open during the match.

On a new host PC, use **Install.cmd**. Hosting and solo sparring require the supported Training bootstrap recording. Setup looks for `261126-032744.clientreplay` in the retail game's `Battlerite/ClientReplays` folder. The recording stays on the host. For an existing copy of the kit, close the private game and host, extract the updated ZIP into the kit folder and run **Update.cmd**.

## Playing from different homes

The invite identifies a host address. Both PCs need a route to that address on **UDP 54322**. On the same LAN, choose the host's Ethernet or Wi-Fi address. Across homes, a private VPN gives both players a reachable address. For example, both players can install Tailscale and sign in, the host can share the host PC with the friend, and the friend can accept the share. Select the host's Tailscale IPv4 address when opening the room. Network access rules must permit the connection. [Tailscale for Windows](https://tailscale.com/docs/install/windows) · [Share a machine](https://tailscale.com/docs/features/sharing)

If you already use UDP port forwarding, forward UDP 54322 to the host PC and launch `"Host Illaoi vs Vesper.cmd" -Address YOUR_LAN_IPV4 -InviteAddress YOUR_PUBLIC_IPV4`. This room admits the first available guest. Use a private network when you want to restrict who can enter.

## If joining fails

Open **Check connection.cmd** on the guest PC and paste the host's invite. The check leaves the guest seat open.

| Result | What to do |
| --- | --- |
| Host reached, gameplay files match, guest seat open | Open **Join.cmd** and paste the invite. |
| Gameplay files differ | Both players extract the same ZIP and run **Update.cmd** in their installed kit folders. |
| Host player has not entered or both seats are occupied | Wait for the host to enter, or have the host open a fresh room for the next match. |
| No room reply | Confirm the room is still open and the invite uses the correct adapter. On the host, allow the kit's **private/server/NativeHealthHost.exe** inbound UDP 54322 on the network used by the friend. Retry the check from the guest PC. |

You can still enter a plain IPv4 address in **Join.cmd** for a direct join to an older compatible host. Use one Windows PC per player for a normal session. The retail player can refuse a second launch on the same desktop.
