/* SPDX-License-Identifier: GPL-2.0-or-later */
#ifndef CYBERCENTER_REMOTE_INPUT_H
#define CYBERCENTER_REMOTE_INPUT_H
#include <stdint.h>
#include <rfb/rfbclient.h>

struct remote_input {
    uint32_t keys[256];
    int enabled;
    int x, y, buttons;
};

int receive_live_input(rfbClient *client, struct remote_input *input);
int release_live_input(rfbClient *client, struct remote_input *input);
#endif
