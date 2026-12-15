# Changes for the private, view-only helper. The hash in CMakeLists.txt pins the upstream source.
set(path "src/libvncclient/rfbclient.c")
file(READ "${path}" source)

function(replace original replacement)
  string(FIND "${source}" "${original}" found)
  if(found EQUAL -1)
    message(FATAL_ERROR "Expected LibVNCClient source was not found")
  endif()
  string(REPLACE "${original}" "${replacement}" source "${source}")
  set(source "${source}" PARENT_SCOPE)
endfunction()

# Apply the same authentication allowlist to RFB 3.3, which selects the scheme server-side.
replace([=[  client->authScheme = authScheme;
  
  switch (authScheme) {]=]
[=[  client->authScheme = authScheme;
  if (authScheme != rfbConnFailed && client->clientAuthSchemes) {
    const uint32_t *allowed = client->clientAuthSchemes;
    while (*allowed && *allowed != authScheme) ++allowed;
    if (!*allowed) {
      rfbClientLog("Unknown authentication scheme from VNC server: %d\n", (int)authScheme);
      return FALSE;
    }
  }

  switch (authScheme) {]=])

# The helper decides whether a completed update needs another request.
replace([=[    if (!SendIncrementalFramebufferUpdateRequest(client))
      return FALSE;

    if (client->FinishedFrameBufferUpdate)]=]
[=[    if (client->FinishedFrameBufferUpdate)]=])

# Write the modified source in the populated build tree.
file(WRITE "${path}" "${source}")
