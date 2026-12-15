/* SPDX-License-Identifier: GPL-2.0-or-later */
#define WIN32_LEAN_AND_MEAN
#include <winsock2.h>
#include <windows.h>
#include <fcntl.h>
#include <io.h>
#include <process.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <rfb/rfbclient.h>

enum { FAILURE = 10, UNSUPPORTED = 21 };
static int result = FAILURE;
static uint8_t *frame;
static uint8_t *coverage;
static size_t missing;
static int updated;
static int complete_update;

static unsigned __stdcall watch_parent(void *unused)
{
    (void)unused;
    /* The parent's private stdin pipe remains open for the session lifetime. */
    (void)getchar();
    ExitProcess(FAILURE);
    return 0;
}

static void classify(const char *format, ...)
{
    const char *unknown = "Unknown authentication scheme";
    if (strncmp(format, unknown, strlen(unknown)) == 0)
        result = UNSUPPORTED;
}

static rfbBool allocate_frame(rfbClient *client)
{
    int width = client->width;
    int height = client->height;
    if (width < 1 || height < 1 || width > 8192 || height > 8192 ||
        (uint64_t)width * height > 18000000)
        return FALSE;

    size_t pixels = (size_t)width * height;
    free(frame);
    free(coverage);
    coverage = NULL;
    frame = calloc(pixels, 4);
    client->frameBuffer = frame;
    missing = pixels;
    updated = 0;
    return frame != NULL;
}

static void changed(rfbClient *client, int x, int y, int width, int height)
{
    if (width < 1 || height < 1 || x < 0 || y < 0 ||
        x + width > client->width || y + height > client->height)
        return;
    updated = 1;
    if (!missing)
        return;
    if (x == 0 && y == 0 && width == client->width && height == client->height) {
        missing = 0;
        return;
    }

    if (!coverage)
        coverage = calloc((size_t)client->width * client->height, 1);
    if (!coverage)
        return;
    for (int row = y; row < y + height; ++row) {
        uint8_t *pixel = coverage + (size_t)row * client->width + x;
        for (int column = 0; column < width; ++column, ++pixel) {
            if (!*pixel) {
                *pixel = 1;
                --missing;
            }
        }
    }
}

static void finished(rfbClient *client)
{
    (void)client;
    complete_update = 1;
    if (!missing) {
        free(coverage);
        coverage = NULL;
    }
}

static int emit_frame(const rfbClient *client, int live)
{
    uint32_t width = (uint32_t)client->width;
    uint32_t height = (uint32_t)client->height;
    if (!live && (width > 480 || height > 270)) {
        if (width * 270 > height * 480) {
            height = height * 480 / width;
            width = 480;
        } else {
            width = width * 270 / height;
            height = 270;
        }
        if (!width) width = 1;
        if (!height) height = 1;
    }
    const uint32_t dimensions[] = {width, height};
    if (fwrite(dimensions, sizeof dimensions, 1, stdout) != 1)
        return 0;
    if (width == (uint32_t)client->width && height == (uint32_t)client->height)
        return fwrite(frame, 4, (size_t)width * height, stdout) == (size_t)width * height
            && fflush(stdout) == 0;

    uint8_t row[480 * 4];
    for (uint32_t y = 0; y < height; ++y) {
        size_t offset = (size_t)(y * client->height / height) * client->width;
        for (uint32_t x = 0; x < width; ++x)
            memcpy(row + x * 4, frame + (offset + x * client->width / width) * 4, 4);
        if (fwrite(row, 4, width, stdout) != width)
            return 0;
    }
    return fflush(stdout) == 0;
}

static void receive_frames(rfbClient *client, int live)
{
    ULONGLONG next_frame = 0;
    for (;;) {
        if (updated && !missing && GetTickCount64() >= next_frame) {
            if (!emit_frame(client, live))
                return;
            if (!live) {
                result = 0;
                return;
            }
            updated = 0;
            next_frame = GetTickCount64() + 100;
        }

        int ready = WaitForMessage(client, 50000);
        if (ready < 0 || (ready > 0 && !HandleRFBServerMessage(client)))
            return;
        if (complete_update) {
            complete_update = 0;
            if ((!updated || live || missing) &&
                !SendFramebufferUpdateRequest(client, 0, 0, client->width, client->height, !missing))
                return;
        }
    }
}

int main(int argc, char **argv)
{
    if (argc != 4 || (strcmp(argv[3], "preview") && strcmp(argv[3], "live")))
        return FAILURE;
    char *end;
    long port = strtol(argv[2], &end, 10);
    if (*end || port < 1 || port > 65535)
        return FAILURE;

    if (_setmode(_fileno(stdin), _O_BINARY) < 0 || _setmode(_fileno(stdout), _O_BINARY) < 0)
        return FAILURE;
    uintptr_t watchdog = _beginthreadex(NULL, 0, watch_parent, NULL, 0, NULL);
    if (!watchdog)
        return FAILURE;
    CloseHandle((HANDLE)watchdog);

    rfbClientLog = classify;
    rfbClientErr = classify;
    rfbClient *client = rfbGetClient(8, 3, 4);
    if (!client)
        return FAILURE;
    free(client->serverHost);
    client->serverHost = _strdup(argv[1]);
    client->serverPort = (int)port;
    client->connectTimeout = 12;
    client->readTimeout = 12;
    client->appData.shareDesktop = TRUE;
    client->appData.viewOnly = TRUE;
    client->appData.useRemoteCursor = FALSE;
    client->appData.encodingsString = "hextile raw";
    client->appData.scaleSetting = 0;
    client->canHandleNewFBSize = TRUE;
    client->format.redShift = 16;
    client->format.greenShift = 8;
    client->format.blueShift = 0;
    client->GetPassword = NULL;
    client->MallocFrameBuffer = allocate_frame;
    client->GotFrameBufferUpdate = changed;
    client->FinishedFrameBufferUpdate = finished;

    const uint32_t schemes[] = {rfbNoAuth, 0};
    SetClientAuthSchemes(client, schemes, -1);
    if (rfbInitClient(client, NULL, NULL)) {
        receive_frames(client, strcmp(argv[3], "live") == 0);
        rfbClientCleanup(client);
    }
    free(frame);
    free(coverage);
    return result;
}
