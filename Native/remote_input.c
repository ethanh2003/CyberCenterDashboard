/* SPDX-License-Identifier: GPL-2.0-or-later */
#define WIN32_LEAN_AND_MEAN
#include <winsock2.h>
#include <windows.h>
#include "remote_input.h"

enum command_type { ENABLE = 1, DISABLE, KEY, POINTER, RESET, WHEEL };

struct command {
    uint32_t type, a, b, c;
};

static int pointer_event(rfbClient *client, struct remote_input *input, int buttons)
{
    int x = input->x < client->width ? input->x : client->width - 1;
    int y = input->y < client->height ? input->y : client->height - 1;
    return SendPointerEvent(client, x, y, buttons);
}

int release_live_input(rfbClient *client, struct remote_input *input)
{
    int ok = 1;
    for (size_t index = 0; index < sizeof input->keys / sizeof input->keys[0]; ++index) {
        if (input->keys[index]) {
            if (!SendKeyEvent(client, input->keys[index], FALSE))
                ok = 0;
            input->keys[index] = 0;
        }
    }
    if (input->buttons && !pointer_event(client, input, 0))
        ok = 0;
    input->buttons = 0;
    return ok;
}

static int key_event(rfbClient *client, struct remote_input *input, uint32_t key, int down)
{
    if (!key)
        return 1;
    uint32_t *empty = NULL;
    for (size_t index = 0; index < sizeof input->keys / sizeof input->keys[0]; ++index) {
        uint32_t *current = &input->keys[index];
        if (*current == key) {
            if (!down)
                *current = 0;
            return SendKeyEvent(client, key, down);
        }
        if (!*current && !empty)
            empty = current;
    }

    if (!down || !empty)
        return 1;
    *empty = key;
    return SendKeyEvent(client, key, TRUE);
}

static int handle(rfbClient *client, struct remote_input *input, struct command command)
{
    switch (command.type) {
    case ENABLE:
        input->enabled = 1;
        client->appData.viewOnly = FALSE;
        return 1;
    case DISABLE: {
        int ok = release_live_input(client, input);
        input->enabled = 0;
        client->appData.viewOnly = TRUE;
        return ok;
    }
    case RESET:
        return release_live_input(client, input);
    default:
        break;
    }

    if (!input->enabled)
        return 1;
    if (command.type == KEY)
        return key_event(client, input, command.a, command.b != 0);
    if (command.type != POINTER && command.type != WHEEL)
        return 0;
    if (command.a >= (uint32_t)client->width || command.b >= (uint32_t)client->height)
        return 1;

    input->x = (int)command.a;
    input->y = (int)command.b;
    if (command.type == WHEEL)
        return pointer_event(client, input, input->buttons | (command.c ? 8 : 16)) &&
            pointer_event(client, input, input->buttons);

    input->buttons = command.c & 7;
    return pointer_event(client, input, input->buttons);
}

int receive_live_input(rfbClient *client, struct remote_input *input)
{
    HANDLE pipe = GetStdHandle(STD_INPUT_HANDLE);
    for (int count = 0; count < 32; ++count) {
        DWORD available;
        struct command command;
        if (!PeekNamedPipe(pipe, NULL, 0, NULL, &available, NULL))
            return 0;
        if (available < sizeof command)
            return 1;

        DWORD read;
        if (!ReadFile(pipe, &command, sizeof command, &read, NULL) || read != sizeof command ||
            !handle(client, input, command))
            return 0;
    }
    return 1;
}
