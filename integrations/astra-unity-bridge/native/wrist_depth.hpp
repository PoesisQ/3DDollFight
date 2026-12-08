#pragma once

#include <astra/capi/astra.h>
#include <winsock2.h>
#include <windows.h>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <iostream>
#include <memory>
#include <string>

// A 4-pixel sampling interval at 640x480 leaves several samples across a palm.
// Depth and the corresponding body labels fit in one local UDP datagram.
class WristDepthSender {
    static constexpr int Width = 160, Height = 120;
    struct Packet {
        char magic[4] = {'D', 'F', 'W', '1'};
        uint16_t width = 0, height = 0; // Original depth grid
        uint64_t hostMs = 0;            // Windows QPC, shared with Python perf_counter
        char session[48]{};
        uint32_t mirrored = 0;
        float worldToPixel[4]{};        // fx, fy (signed), cx, cy in the SDK body frame
        orbbec_camera_params cameras{};
        uint16_t mm[Width * Height]{};
        uint8_t person[Width * Height]{};
    } packet;
    static_assert(offsetof(Packet, mm) == 204, "Depth packet must match wrist_depth.py");
    static constexpr size_t WireSize = offsetof(Packet, person) + Width * Height;
    SOCKET socket_ = INVALID_SOCKET;
    std::unique_ptr<astra_bodymask_t> bodyMask;
    sockaddr_in target{};
    LARGE_INTEGER frequency{};
    bool ready = false;
    uint64_t lastMs = 0;
public:
    ~WristDepthSender() { if (socket_ != INVALID_SOCKET) closesocket(socket_); }

    void open(int port, const std::string& session) {
        if (!port || session.size() >= sizeof(packet.session)) return;
        socket_ = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
        if (socket_ == INVALID_SOCKET) return;
        u_long nonblocking = 1;
        ioctlsocket(socket_, FIONBIO, &nonblocking);
        target.sin_family = AF_INET;
        target.sin_port = htons(static_cast<u_short>(port));
        target.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
        std::memcpy(packet.session, session.c_str(), session.size() + 1);
        QueryPerformanceFrequency(&frequency);
        bodyMask = std::make_unique<astra_bodymask_t>();
    }

    void configure(astra_streamsetconnection_t camera, astra_depthstream_t depth) {
        ready = false;
        if (socket_ == INVALID_SOCKET || !frequency.QuadPart) return;
        bool registered = true, mirrored = false;
        float cx, cy, x1, y1, ignored;
        if (astra_stream_start(depth) != ASTRA_STATUS_SUCCESS ||
            astra_depthstream_get_registration(depth, &registered) != ASTRA_STATUS_SUCCESS || registered ||
            astra_imagestream_get_mirroring(reinterpret_cast<astra_imagestream_t>(depth), &mirrored) != ASTRA_STATUS_SUCCESS ||
            astra_get_orbbec_camera_params(camera, &packet.cameras) != ASTRA_STATUS_SUCCESS ||
            astra_convert_world_to_depth(depth, 0, 0, 1000, &cx, &cy, &ignored) != ASTRA_STATUS_SUCCESS ||
            astra_convert_world_to_depth(depth, 100, 100, 1000, &x1, &y1, &ignored) != ASTRA_STATUS_SUCCESS) {
            std::cerr << "Wrist depth unavailable: raw depth or camera calibration unavailable.\n";
            return;
        }
        packet.worldToPixel[0] = (x1 - cx) * 10;
        packet.worldToPixel[1] = (y1 - cy) * 10;
        packet.worldToPixel[2] = cx; packet.worldToPixel[3] = cy;
        packet.mirrored = mirrored ? 1u : 0u;
        ready = std::abs(packet.worldToPixel[0]) > 1 && std::abs(packet.worldToPixel[1]) > 1;
        std::cout << "Wrist depth calibration: mirrored=" << mirrored << " SDK fx/fy="
                  << packet.worldToPixel[0] << '/' << packet.worldToPixel[1]
                  << " RGB fx/fy=" << packet.cameras.r_intr_p[0] << '/' << packet.cameras.r_intr_p[1]
                  << " translation=" << packet.cameras.r2l_t[0] << ',' << packet.cameras.r2l_t[1]
                  << ',' << packet.cameras.r2l_t[2] << '\n';
    }

    void publish(astra_reader_frame_t frame, astra_bodyframe_t body) {
        if (!ready) return;
        LARGE_INTEGER tick{};
        QueryPerformanceCounter(&tick);
        uint64_t ms = static_cast<uint64_t>(1000.0 * tick.QuadPart / frequency.QuadPart);
        if (ms - lastMs < 32) return;
        astra_depthframe_t depth = nullptr;
        astra_image_metadata_t shape{};
        int16_t* values = nullptr;
        uint32_t bytes = 0;
        if (astra_frame_get_depthframe(frame, &depth) != ASTRA_STATUS_SUCCESS ||
            astra_depthframe_get_metadata(depth, &shape) != ASTRA_STATUS_SUCCESS ||
            astra_depthframe_get_data_ptr(depth, &values, &bytes) != ASTRA_STATUS_SUCCESS ||
            !values || shape.width != 640 || shape.height != 480 || bytes < 640u * 480u * 2u) return;
        bool hasMask = astra_bodyframe_bodymask(body, bodyMask.get()) == ASTRA_STATUS_SUCCESS &&
                       bodyMask->width == 640 && bodyMask->height == 480;
        packet.width = 640; packet.height = 480; packet.hostMs = ms;
        for (int y = 0; y < Height; ++y) {
            for (int x = 0; x < Width; ++x) {
                int i = y * Width + x, src = (4 * y + 2) * 640 + 4 * x + 2;
                packet.mm[i] = values[src] > 0 ? static_cast<uint16_t>(values[src]) : 0;
                packet.person[i] = hasMask ? bodyMask->data[src] : 0;
            }
        }
        sendto(socket_, reinterpret_cast<const char*>(&packet), static_cast<int>(WireSize), 0,
               reinterpret_cast<const sockaddr*>(&target), sizeof(target));
        lastMs = ms;
    }
};
