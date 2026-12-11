#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>
#include <io.h>
#include <astra/capi/astra.h>
#include <algorithm>
#include <array>
#include <atomic>
#include <chrono>
#include <cmath>
#include <condition_variable>
#include <cstdint>
#include <cstring>
#include <fstream>
#include <iomanip>
#include <iostream>
#include <fstream>
#include <locale>
#include <mutex>
#include <sstream>
#include <stdexcept>
#include <string>
#include <thread>
#include <unordered_map>
#include <vector>
#include "wrist_depth.hpp"

namespace {
volatile LONG running = 1;
BOOL WINAPI stop(DWORD) { InterlockedExchange(&running, 0); return TRUE; }
bool isRunning() { return InterlockedCompareExchange(&running, 1, 1) != 0; }

// Copies everything written to a stream into a file as well. The bridge's
// window is a plain console that is gone as soon as it is closed, and the one
// line that matters ("ERROR: ...") is exactly the line nobody manages to read
// before the window scrolls or the session ends. With --log the same text
// stays on disk for the next run to read.
class TeeBuf : public std::streambuf {
public:
    TeeBuf(std::streambuf* console, std::ofstream& file) : console_(console), file_(file) {}
protected:
    int_type overflow(int_type c) override {
        if (c != traits_type::eof()) {
            console_->sputc(static_cast<char>(c));
            file_.put(static_cast<char>(c));
        }
        return c;
    }
    std::streamsize xsputn(const char* text, std::streamsize count) override {
        console_->sputn(text, count);
        file_.write(text, count);
        return count;
    }
    int sync() override {
        console_->pubsync();
        file_.flush();
        return 0;
    }
private:
    std::streambuf* console_;
    std::ofstream& file_;
};

std::ofstream g_log;
// Deliberately never deleted: std::cout outlives every local in main, and a
// freed streambuf would be flushed into freed memory at exit.
void teeToFile(const std::string& path) {
    g_log.open(path, std::ios::out | std::ios::trunc);
    if (!g_log) {
        std::cerr << "WARNING: cannot write log " << path << '\n';
        return;
    }
    std::cout.rdbuf(new TeeBuf(std::cout.rdbuf(), g_log));
    std::cerr.rdbuf(new TeeBuf(std::cerr.rdbuf(), g_log));
    std::cout << "Log: " << path << '\n';
}

// "320x240" -> {320, 240}. Empty keeps whatever the SDK picked, which is
// 640x480 for both streams.
void check(astra_status_t rc, const char* operation);

struct RequestedMode {
    uint32_t width = 0, height = 0;
    bool set = false;
};

RequestedMode parseMode(const std::string& text) {
    RequestedMode mode;
    if (text.empty()) return mode;
    const auto at = text.find('x');
    if (at == std::string::npos) throw std::runtime_error("Mode must look like 320x240, got " + text);
    mode.width = static_cast<uint32_t>(std::stoul(text.substr(0, at)));
    mode.height = static_cast<uint32_t>(std::stoul(text.substr(at + 1)));
    mode.set = true;
    return mode;
}

// Two cameras share one USB 2.0 bus, and 640x480 RGB at 30 fps alone is
// 16 MB/s per camera. Asking the camera for a smaller colour mode is the only
// way both can keep the SDK's own depth-to-colour mapping, which is what puts
// the skeleton on the player. The list comes from the device, so an unsupported
// size fails loudly here instead of silently falling back.
void applyMode(astra_imagestream_t stream, const RequestedMode& wanted, const char* name) {
    if (!wanted.set) return;
    astra_result_token_t token{};
    uint32_t count = 0;
    if (astra_imagestream_request_modes(stream, &token, &count) != ASTRA_STATUS_SUCCESS || count == 0)
        throw std::runtime_error(std::string("No mode list for ") + name);
    std::vector<astra_imagestream_mode_t> modes(count);
    for (int attempt = 0; attempt < 100; ++attempt) {
        if (astra_imagestream_get_modes_result(stream, token, modes.data(), count) == ASTRA_STATUS_SUCCESS)
            break;
        std::this_thread::sleep_for(std::chrono::milliseconds(50));
    }
    for (const auto& mode : modes) {
        if (mode.width == wanted.width && mode.height == wanted.height) {
            check(astra_imagestream_set_mode(stream, &mode), "set_mode");
            std::cout << name << " mode " << mode.width << 'x' << mode.height << '@'
                      << static_cast<int>(mode.fps) << '\n';
            return;
        }
    }
    throw std::runtime_error(std::string("Camera has no ") + name + " mode " +
                             std::to_string(wanted.width) + "x" + std::to_string(wanted.height));
}

void check(astra_status_t rc, const char* operation) {
    if (rc != ASTRA_STATUS_SUCCESS)
        throw std::runtime_error(std::string(operation) + " failed (Astra status " + std::to_string(rc) + ")");
}

// Every resolution and frame rate the camera offers, per stream. Two cameras on
// one USB 2.0 bus cannot both run depth at 30 fps and colour at 30 fps, so the
// question "is there a smaller colour mode?" decides whether the SKD can keep
// doing the depth-to-colour alignment on its own. Guessing at it is pointless:
// the camera answers in a second.
void listModes(const std::string& license, const std::string& uri) {
    if (!license.empty()) check(orbbec_body_tracking_set_license(license.c_str()), "set_license");
    check(astra_initialize(), "initialize");
    astra_streamsetconnection_t set = nullptr;
    check(astra_streamset_open(uri.c_str(), &set), "streamset_open");
    astra_reader_t reader = nullptr;
    check(astra_reader_create(set, &reader), "reader_create");
    auto describe = [](astra_imagestream_t stream, const char* name) {
        astra_result_token_t token{};
        uint32_t count = 0;
        if (astra_imagestream_request_modes(stream, &token, &count) != ASTRA_STATUS_SUCCESS || count == 0) {
            std::cout << name << ": no mode list\n";
            return;
        }
        std::vector<astra_imagestream_mode_t> modes(count);
        for (int attempt = 0; attempt < 100; ++attempt) {
            if (astra_imagestream_get_modes_result(stream, token, modes.data(), count) == ASTRA_STATUS_SUCCESS)
                break;
            std::this_thread::sleep_for(std::chrono::milliseconds(50));
        }
        for (const auto& mode : modes)
            std::cout << name << " id=" << mode.id << ' ' << mode.width << 'x' << mode.height
                      << '@' << static_cast<int>(mode.fps) << " fmt=" << static_cast<int>(mode.pixelFormat) << '\n';
    };
    astra_colorstream_t color = nullptr;
    if (astra_reader_get_colorstream(reader, &color) == ASTRA_STATUS_SUCCESS)
        describe(reinterpret_cast<astra_imagestream_t>(color), "color");
    astra_depthstream_t depth = nullptr;
    if (astra_reader_get_depthstream(reader, &depth) == ASTRA_STATUS_SUCCESS)
        describe(reinterpret_cast<astra_imagestream_t>(depth), "depth");
    astra_reader_destroy(&reader);
    astra_streamset_close(&set);
    astra_terminate();
}
RequestedMode g_colorMode;
RequestedMode g_depthMode;
int g_colorHold = 0;
// --project-world: build the joint pixels from the joint's 3D position and the
// depth stream's own field of view, instead of forwarding the SDK's
// depthPosition. depthPosition is the SDK's depth-to-colour projection, and with
// no colour stream running it is computed against a calibration that was never
// loaded - which is why the skeleton sits a hundred pixels off the player on the
// two-camera rig and perfectly on him in the single-camera one.
bool g_projectWorld = false;
// Square-pixel 640x480 pinhole fallback fitted to live Astra P1/P2 depth grids
// (579.9 and 579.0 px). When factory RGB/IR calibration is readable from the
// live sensor, projectWorldPixel uses the exact IR->RGB baseline and RGB lens.
float g_focalX = 579.5f, g_focalY = 579.5f;

struct CameraProjection {
    bool hasFactory = false;
    bool depthMirrored = true;
    orbbec_camera_params params{};

    void reset() {
        hasFactory = false;
        depthMirrored = true;
        params = {};
    }

    void configure(astra_streamsetconnection_t camera, astra_depthstream_t depth) {
        reset();
        if (!camera || !depth) return;
        bool mirrored = true;
        if (astra_imagestream_get_mirroring(reinterpret_cast<astra_imagestream_t>(depth), &mirrored) == ASTRA_STATUS_SUCCESS)
            depthMirrored = mirrored;
        orbbec_camera_params p{};
        if (astra_get_orbbec_camera_params(camera, &p) != ASTRA_STATUS_SUCCESS) return;
        const float fx = p.r_intr_p[0], fy = p.r_intr_p[1], cx = p.r_intr_p[2], cy = p.r_intr_p[3];
        if (!std::isfinite(fx) || !std::isfinite(fy) || !std::isfinite(cx) || !std::isfinite(cy)) return;
        if (fx < 200.f || fx > 1500.f || fy < 200.f || fy > 1500.f) return;
        for (float v : p.r2l_r) if (!std::isfinite(v)) return;
        for (float v : p.r2l_t) if (!std::isfinite(v) || std::abs(v) > 200.f) return;
        const float det = p.r2l_r[0] * (p.r2l_r[4] * p.r2l_r[8] - p.r2l_r[5] * p.r2l_r[7])
                        - p.r2l_r[1] * (p.r2l_r[3] * p.r2l_r[8] - p.r2l_r[5] * p.r2l_r[6])
                        + p.r2l_r[2] * (p.r2l_r[3] * p.r2l_r[7] - p.r2l_r[4] * p.r2l_r[6]);
        if (std::abs(det - 1.f) > 0.05f) return;
        params = p;
        hasFactory = true;
    }

    void project(astra_vector3f_t world, float& sx, float& sy) const {
        const float z = world.z > 1.f ? world.z : 1.f;
        if (hasFactory) {
            const float irX = depthMirrored ? -world.x : world.x;
            const float irY = -world.y;
            const float irZ = z;
            const auto& r = params.r2l_r;
            const auto& t = params.r2l_t;
            const float rgbX = r[0] * irX + r[1] * irY + r[2] * irZ + t[0];
            const float rgbY = r[3] * irX + r[4] * irY + r[5] * irZ + t[1];
            const float rgbZ = r[6] * irX + r[7] * irY + r[8] * irZ + t[2];
            if (rgbZ > 1.f) {
                const float u = params.r_intr_p[2] + params.r_intr_p[0] * (rgbX / rgbZ);
                const float v = params.r_intr_p[3] + params.r_intr_p[1] * (rgbY / rgbZ);
                sx = (ASTRA_TEMP_IMAGE_WIDTH - 1.f) - u;
                sy = v;
                return;
            }
        }
        sx = ASTRA_TEMP_IMAGE_WIDTH * 0.5f + world.x * g_focalX / z;
        sy = ASTRA_TEMP_IMAGE_HEIGHT * 0.5f - world.y * g_focalY / z;
    }
};
CameraProjection g_projection;

struct Sensor {
    bool initialized = false;
    astra_streamsetconnection_t sensor = nullptr;
    astra_reader_t reader = nullptr;
    astra_bodystream_t body = nullptr;
    astra_colorstream_t color = nullptr;
    // Kept only for what it can say about itself: the grid its pixels are
    // projected into, its field of view, whether the SDK is registering it to
    // the colour camera, and its serial. The preview needs all four to put a
    // joint on the picture, and guessing any of them is what puts the skeleton
    // next to the player instead of on him.
    astra_depthstream_t depth = nullptr;
    ~Sensor() { reset(false); }
    // Drops every handle this object holds, then shuts the SDK down if this
    // object started it. Has to survive being called twice - the open retry
    // loop uses it after a failure and the destructor uses it again - so it
    // nulls each handle as it goes.
    //
    // The pause matters. Astra leaves the camera streaming when a process dies
    // without closing the streamset, and Windows keeps the USB interface busy
    // for a moment after it is released. Reopening inside that window is what
    // prints "Failed to send a USB control request", so a retry waits here.
    void reset(bool pause = true) {
        if (color) { astra_stream_stop(color); color = nullptr; }
        if (depth) { astra_stream_stop(depth); depth = nullptr; }
        if (body) { astra_stream_stop(body); body = nullptr; }
        if (reader) { astra_reader_destroy(&reader); reader = nullptr; }
        if (sensor) { astra_streamset_close(&sensor); sensor = nullptr; }
        if (initialized) { astra_terminate(); initialized = false; }
        if (pause) std::this_thread::sleep_for(std::chrono::milliseconds(250));
    }
    void open(const std::string& licensePath, const std::string& uri = "device/default",
              bool initialize = true, bool withColor = false) {
        if (initialize) { check(astra_initialize(), "astra_initialize"); initialized = true; }
        if (initialize && !licensePath.empty()) {
            std::ifstream f(licensePath, std::ios::binary);
            if (!f) throw std::runtime_error("Cannot read license file");
            std::string key((std::istreambuf_iterator<char>(f)), {});
            if (key.compare(0, 3, "\xef\xbb\xbf") == 0) key.erase(0, 3);
            auto first = key.find_first_not_of(" \t\r\n");
            auto last = key.find_last_not_of(" \t\r\n");
            if (first == std::string::npos) throw std::runtime_error("License file is empty");
            key = key.substr(first, last - first + 1);
            check(orbbec_body_tracking_set_license(key.c_str()), "body license");
        } else if (initialize) std::cout << "Using the SDK built-in trial.\n";
        check(astra_streamset_open(uri.c_str(), &sensor), "streamset_open");
        bool available = false;
        check(astra_streamset_is_available(sensor, &available), "streamset_is_available");
        if (!available) throw std::runtime_error("Camera " + uri + " is unavailable. Connect the Astra camera and close other viewers.");
        check(astra_reader_create(sensor, &reader), "reader_create");
        check(astra_reader_get_bodystream(reader, &body), "get_bodystream");
        check(astra_reader_get_depthstream(reader, &depth), "get_depthstream");
        if (withColor) check(astra_reader_get_colorstream(reader, &color), "get_colorstream");
        // Before the body stream starts, because that is what starts depth.
        applyMode(reinterpret_cast<astra_imagestream_t>(depth), g_depthMode, "depth");
        if (withColor) applyMode(reinterpret_cast<astra_imagestream_t>(color), g_colorMode, "color");
        // Registration is on by default and it warps the depth image into the
        // colour camera's frame. With the colour stream running that is exactly
        // right - it is why the single-camera preview put the skeleton on the
        // player without a single correction. With no colour stream there is
        // nothing to aim it at (the D2C mode reads back invalid), the warp lands
        // somewhere arbitrary, and every joint is drawn a couple of hundred
        // pixels away from the body it belongs to. Two cameras cannot both run
        // the SDK colour stream - that is the whole reason the preview takes its
        // colour from UVC - so the raw depth grid is the only frame that the
        // UVC picture can be matched against.
        check(astra_bodystream_set_default_body_features(body, ASTRA_BODY_TRACKING_JOINTS), "set_joint_features");
        check(astra_bodystream_set_skeleton_profile(body, ASTRA_SKELETON_PROFILE_FULL), "set_full_skeleton");
        check(astra_stream_start(body), "stream_start");
        // After the stream is up, not before: set first, the mode negotiation
        // overwrites it and registration comes back on (the log says so).
        if (!withColor) check(astra_depthstream_set_registration(depth, false), "set_registration");
        g_projection.configure(sensor, depth);
    }
    // Colour is started separately, after every camera is open. Starting
    // sensor0's colour first and opening sensor1 afterwards left sensor0
    // publishing all-zero frames for the whole session - the stream was
    // running (frame index climbing, 20 fps) but no pixel ever arrived.
    void startColor() {
        if (color) check(astra_stream_start(color), "start_color");
    }
    // Used by --color-hold after the SDK has read the camera's own
    // depth-to-colour calibration: from then on the picture comes from UVC.
    void stopColor() {
        if (color) { astra_stream_stop(color); color = nullptr; }
    }
    // Only for --dump-depth. The body stream consumes depth internally and does
    // not put it on the reader frame, so a dump has to ask for the stream the
    // ordinary way - which also means paying its bandwidth while it runs.
    void startDepth() {
        if (depth) check(astra_stream_start(depth), "start_depth");
    }
    void disableRegistration() {
        if (depth) check(astra_depthstream_set_registration(depth, false), "set_registration");
    }
    // Everything a consumer would need to put a joint on a picture. Printed once
    // per camera so a log can answer "which camera is this, in which grid, seen
    // through which lens" without anyone re-running with a debugger attached.
    void describe(const std::string& role) const {
        if (!depth) return;
        char serial[64] = {0};
        if (astra_depthstream_get_serialnumber(depth, serial, sizeof(serial)) != ASTRA_STATUS_SUCCESS)
            serial[0] = '\0';
        bool registered = false;
        astra_depthstream_get_registration(depth, &registered);
        float dh = 0.f, dv = 0.f, ch = 0.f, cv = 0.f;
        astra_depthstream_get_hfov(depth, &dh);
        astra_depthstream_get_vfov(depth, &dv);
        int d2c = -1;
        astra_depthstream_get_d2c_resolution(depth, &d2c);
        std::ostringstream o;
        o.imbue(std::locale::classic());
        o << role << " identity: serial=" << (serial[0] ? serial : "?")
          << " depthGrid=" << ASTRA_TEMP_IMAGE_WIDTH << 'x' << ASTRA_TEMP_IMAGE_HEIGHT
          << " depthFov=" << dh << 'x' << dv
          << " registration=" << (registered ? "on" : "off")
          << " d2cMode=" << d2c;
        if (color) {
            astra_imagestream_get_hfov(reinterpret_cast<astra_imagestream_t>(color), &ch);
            astra_imagestream_get_vfov(reinterpret_cast<astra_imagestream_t>(color), &cv);
            o << " colorFov=" << ch << 'x' << cv;
        }
        std::cout << o.str() << std::endl;
    }
};
struct Socket {
    SOCKET value = INVALID_SOCKET;
    bool initialized = false;
    sockaddr_in target{};
    ~Socket() { if (value != INVALID_SOCKET) closesocket(value); if (initialized) WSACleanup(); }
    void open(const std::string& host, int port) {
        WSADATA data{};
        if (WSAStartup(MAKEWORD(2, 2), &data)) throw std::runtime_error("WSAStartup failed");
        initialized = true;
        target.sin_family = AF_INET; target.sin_port = htons(static_cast<u_short>(port));
        if (inet_pton(AF_INET, host.c_str(), &target.sin_addr) != 1)
            throw std::runtime_error("--host must be an IPv4 address");
        value = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
        if (value == INVALID_SOCKET) throw std::runtime_error("Cannot create UDP socket");
    }
    void send(const std::string& json) {
        if (json.size() > 60000) throw std::runtime_error("Skeleton packet exceeds 60000 bytes");
        if (sendto(value, json.data(), static_cast<int>(json.size()), 0,
                   reinterpret_cast<const sockaddr*>(&target), sizeof(target)) == SOCKET_ERROR)
            throw std::runtime_error("UDP send failed: " + std::to_string(WSAGetLastError()));
    }
};
struct ColorFeed {
    struct Frame {
        std::vector<uint8_t> rgb;
        uint32_t width = 0, height = 0, index = 0;
        uint64_t timestamp = 0;
        bool fresh = false;
    };
    SOCKET listener = INVALID_SOCKET;
    std::thread worker;
    std::mutex gate;
    std::condition_variable changed;
    Frame latest;
    std::atomic<bool> connected{false};
    bool active = false;

    ~ColorFeed() { close(); }

    void open(int port) {
        listener = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
        if (listener == INVALID_SOCKET) throw std::runtime_error("Cannot create color socket");
        sockaddr_in address{};
        address.sin_family = AF_INET;
        address.sin_port = htons(static_cast<u_short>(port));
        inet_pton(AF_INET, "127.0.0.1", &address.sin_addr);
        // A closed listener leaves its served connection in TIME_WAIT, and on
        // Windows that keeps the port unusable for a minute or two. Unity starts
        // a bridge per Play session, so without this a quick restart fails with
        // "Cannot bind color port" and the session runs on hand data only.
        BOOL reuse = TRUE;
        setsockopt(listener, SOL_SOCKET, SO_REUSEADDR, reinterpret_cast<const char*>(&reuse), sizeof(reuse));
        if (bind(listener, reinterpret_cast<const sockaddr*>(&address), sizeof(address)) == SOCKET_ERROR)
            throw std::runtime_error("Cannot bind color port " + std::to_string(port));
        if (listen(listener, 1) == SOCKET_ERROR)
            throw std::runtime_error("Cannot listen on color port " + std::to_string(port));
        active = true;
        worker = std::thread([this] { acceptLoop(); });
    }

    void close() {
        if (!active) return;
        active = false;
        changed.notify_all();
        if (listener != INVALID_SOCKET) { closesocket(listener); listener = INVALID_SOCKET; }
        if (worker.joinable()) worker.join();
    }

    // Called from the capture loop. Copies only while a tracker is attached.
    void publish(const uint8_t* data, uint32_t width, uint32_t height, uint32_t index, uint64_t timestamp) {
        if (!connected.load()) return;
        std::lock_guard<std::mutex> lock(gate);
        latest.rgb.assign(data, data + static_cast<size_t>(width) * height * 3);
        latest.width = width; latest.height = height;
        latest.index = index; latest.timestamp = timestamp; latest.fresh = true;
        changed.notify_one();
    }

    void acceptLoop() {
        while (active) {
            SOCKET peer = accept(listener, nullptr, nullptr);
            if (peer == INVALID_SOCKET) {
                if (!active) break;
                std::this_thread::sleep_for(std::chrono::milliseconds(50));
                continue;
            }
            DWORD timeout = 2000;
            setsockopt(peer, SOL_SOCKET, SO_SNDTIMEO, reinterpret_cast<const char*>(&timeout), sizeof(timeout));
            connected = true;
            serve(peer);
            connected = false;
            closesocket(peer);
        }
    }

    void serve(SOCKET peer) {
        Frame outgoing;
        while (active) {
            {
                std::unique_lock<std::mutex> lock(gate);
                changed.wait_for(lock, std::chrono::milliseconds(100), [this] { return latest.fresh || !active; });
                if (!active) return;
                if (!latest.fresh) continue;
                outgoing = latest;
                latest.fresh = false;
            }
            uint8_t header[24];
            std::memcpy(header, "DFCF", 4);
            store(header + 4, outgoing.width);
            store(header + 8, outgoing.height);
            store(header + 12, outgoing.index);
            store(header + 16, static_cast<uint32_t>(outgoing.timestamp & 0xffffffffull));
            store(header + 20, static_cast<uint32_t>(outgoing.timestamp >> 32));
            if (!sendAll(peer, header, sizeof(header))) return;
            if (!outgoing.rgb.empty() && !sendAll(peer, outgoing.rgb.data(), outgoing.rgb.size())) return;
        }
    }

    static void store(uint8_t* target, uint32_t value) {
        target[0] = static_cast<uint8_t>(value & 0xff);
        target[1] = static_cast<uint8_t>((value >> 8) & 0xff);
        target[2] = static_cast<uint8_t>((value >> 16) & 0xff);
        target[3] = static_cast<uint8_t>((value >> 24) & 0xff);
    }

    static bool sendAll(SOCKET peer, const uint8_t* data, size_t size) {
        size_t sent = 0;
        while (sent < size) {
            int chunk = send(peer, reinterpret_cast<const char*>(data + sent),
                             static_cast<int>(std::min<size_t>(size - sent, 65536)), 0);
            if (chunk <= 0) return false;
            sent += static_cast<size_t>(chunk);
        }
        return true;
    }
};
float finite(float x) { return std::isfinite(x) ? x : 0.f; }
// One depth frame, as a picture. Writing it next to the colour frame the preview
// saves answers the only question that matters when a skeleton sits next to the
// player instead of on him: are the two pictures the same view of the room?
// Guessing that answer from a wrist is how the offset got "fixed" with a fit.
bool writeDepthPgm(const std::string& path, const uint16_t* data, int width, int height) {
    if (!data || width <= 0 || height <= 0) return false;
    std::ofstream out(path, std::ios::binary);
    if (!out) return false;
    out << "P5\n" << width << ' ' << height << "\n255\n";
    for (int i = 0; i < width * height; ++i) {
        const unsigned mm = data[i];
        // Near is bright, far is dark, no return is black - the usual depth view.
        unsigned value = mm == 0 || mm > 5000 ? 0u : static_cast<unsigned>(255 - mm * 255 / 5000);
        out.put(static_cast<char>(value));
    }
    return static_cast<bool>(out);
}
void vec(std::ostream& o, astra_vector3f_t p) {
    o << "{\"x\":" << finite(p.x) << ",\"y\":" << finite(p.y) << ",\"z\":" << finite(p.z) << '}';
}
// A joint the SDK has stopped tracking is still reported - at a position the
// SDK guessed from the rest of the body. Drawn as a skeleton that guess reads
// as the joint teleporting: measured on 2026-11-28, 62% of the head's jumps
// over 25 px happened on frames where the SDK had already dropped the joint,
// and neither consumer (the preview, Unity) looks at the status field, so the
// guess has always been drawn as if it were real. Hold the last tracked point
// for a moment instead, and only accept the guess once it lands close enough
// to be plausible. The status the SDK reported still travels with the joint,
// so a consumer that does care can still tell a held point from a live one.
// Filter out implausible low-confidence body-model teleports without freezing
// lost joints in place. Freezing a lost joint for 1.2 s and upgrading status 0
// to status 1 fed downstream filters dozens of fake zero-velocity observations
// followed by a 300-580 mm single-frame snap, and blocked optical wrist
// handoff. Untracked joints now travel as status 0 immediately; low-confidence
// guesses that teleport away from the last tracked joint are also dropped to 0.
struct JointHold {
    astra_vector3f_t p{};
    long long atMs = 0;
    bool valid = false;
};
constexpr long long kLowConfWindowMs = 300;
constexpr float kRigidMm = 90.f;     // head, spine, hips
constexpr float kLimbMm = 200.f;     // arms and legs
astra_vector3f_t steadyJoint(int bodyId, int joint, astra_vector3f_t p, int& status, long long nowMs) {
    static std::unordered_map<int, JointHold> holds;   // one bridge process, one thread
    auto& h = holds[bodyId * 64 + joint];
    if (status == ASTRA_JOINT_STATUS_TRACKED) {
        h.p = p; h.atMs = nowMs; h.valid = true;
        return p;
    }
    if (status <= ASTRA_JOINT_STATUS_NOT_TRACKED) {
        status = 0;
        return astra_vector3f_t{};
    }
    const bool limb = joint == 3 || joint == 4 || joint == 6 || joint == 7
                   || joint == 16 || joint == 17
                   || joint == 11 || joint == 12 || joint == 14 || joint == 15;
    const float limit = limb ? kLimbMm : kRigidMm;
    if (h.valid && nowMs - h.atMs <= kLowConfWindowMs) {
        const float dx = p.x - h.p.x, dy = p.y - h.p.y, dz = p.z - h.p.z;
        if (dx * dx + dy * dy + dz * dz > limit * limit) {
            status = 0;
            return astra_vector3f_t{};
        }
    }
    return p;
}
std::string packet(const astra_body_list_t& list, long long sequence, int sourceFrame,
                   const std::string& session, long long timestamp, bool simulated) {
    std::ostringstream o; o.imbue(std::locale::classic()); o << std::fixed << std::setprecision(3);
    o << "{\"version\":1,\"session\":\"" << session << "\",\"sequence\":" << sequence
      << ",\"sourceFrame\":" << sourceFrame << ",\"timestampMs\":" << timestamp
      << ",\"simulated\":" << (simulated ? "true" : "false") << ",\"units\":\"mm\""
      // Pixel grid the per-joint "screen" positions below are expressed in. The
      // sensor is the only thing that knows this, so it has to travel with them.
      << ",\"screen\":{\"width\":" << ASTRA_TEMP_IMAGE_WIDTH << ",\"height\":" << ASTRA_TEMP_IMAGE_HEIGHT << "}"
      << ",\"bodies\":[";
    for (int i = 0; i < std::clamp(list.count, 0, ASTRA_MAX_BODIES); ++i) {
        if (i) o << ',';
        const auto& b = list.bodies[i];
        const bool tracked = b.status == ASTRA_BODY_STATUS_TRACKING || b.status == ASTRA_BODY_STATUS_TRACKING_STARTED;
        const bool hasJoints = tracked && (b.features & ASTRA_BODY_TRACKING_JOINTS);
        o << "{\"id\":" << int(b.id) << ",\"status\":" << int(b.status) << ",\"joints\":[";
        for (int j = 0; j < ASTRA_MAX_JOINTS; ++j) {
            if (j) o << ',';
            const auto& joint = b.joints[j];
            const auto raw = joint.worldPosition;
            const bool valid = hasJoints && std::isfinite(raw.x) && std::isfinite(raw.y) && std::isfinite(raw.z);
            // A joint the SDK has lost keeps its last tracked point until the
            // guess comes back to something plausible (see steadyJoint). The
            // status travels with the point: a held joint is reported as
            // low-confidence, not as the not-tracked the sensor sent.
            int status = valid ? int(joint.status) : 0;
            const astra_vector3f_t p = valid
                ? steadyJoint(int(b.id), j, raw, status, timestamp) : astra_vector3f_t{};
            const bool reportJoint = valid && status > 0;
            const auto s = joint.depthPosition;
            float sx = s.x, sy = s.y;
            if (g_projectWorld && reportJoint) {
                g_projection.project(p, sx, sy);
            }
            const bool onScreen = reportJoint && std::isfinite(sx) && std::isfinite(sy) && (sx > 0.f || sy > 0.f);
            const bool depthOk = reportJoint && std::isfinite(s.x) && std::isfinite(s.y) && (s.x > 0.f || s.y > 0.f);
            o << "{\"type\":" << j << ",\"status\":" << (reportJoint ? status : 0) << ",\"position\":";
            vec(o, reportJoint ? p : astra_vector3f_t{});
            o << ",\"screen\":{\"ok\":" << (onScreen ? "true" : "false")
              << ",\"x\":" << finite(onScreen ? sx : 0.f) << ",\"y\":" << finite(onScreen ? sy : 0.f) << '}';
            o << ",\"depth\":{\"ok\":" << (depthOk ? "true" : "false")
              << ",\"x\":" << finite(depthOk ? s.x : 0.f) << ",\"y\":" << finite(depthOk ? s.y : 0.f) << '}';
            const auto& r = joint.orientation;
            o << ",\"orientation\":[" << finite(r.m00) << ',' << finite(r.m01) << ',' << finite(r.m02)
              << ',' << finite(r.m10) << ',' << finite(r.m11) << ',' << finite(r.m12)
              << ',' << finite(r.m20) << ',' << finite(r.m21) << ',' << finite(r.m22) << "]}";
        }
        o << "]}";
    }
    o << "]}"; return o.str();
}
astra_body_list_t simulate(double seconds, double warmup = 2.0) {
    // First two seconds: T pose for calibration. Then bend/lift both arms.
    astra_body_list_t list{}; list.count = 1;
    auto& b = list.bodies[0]; b.id = 1; b.status = ASTRA_BODY_STATUS_TRACKING; b.features = ASTRA_BODY_TRACKING_JOINTS;
    astra_vector3f_t p[ASTRA_MAX_JOINTS] = {
        {0,750,2000},{0,500,2000},{-230,500,2000},{-520,500,2000},{-870,500,2000},
        {230,500,2000},{520,500,2000},{870,500,2000},{0,250,2000},{0,0,2000},
        {-130,-30,2000},{-130,-460,2000},{-130,-890,2000},
        {130,-30,2000},{130,-460,2000},{130,-890,2000},
        {-790,500,2000},{790,500,2000},{0,600,2000}};
    const double t = std::max(0., seconds - warmup);
    const float angle = static_cast<float>(0.8 * std::sin(t * 1.5));
    for (int id : {3,4,16,6,7,17}) {
        const int shoulder = (id == 3 || id == 4 || id == 16) ? 2 : 5;
        const float sign = shoulder == 2 ? -1.f : 1.f;
        const float length = std::abs(p[id].x - p[shoulder].x);
        p[id].x = p[shoulder].x + sign * length * std::cos(angle);
        p[id].y += length * std::sin(angle);
    }
    for (int j = 0; j < ASTRA_MAX_JOINTS; ++j) {
        auto& joint = b.joints[j]; joint.type = static_cast<uint8_t>(j);
        joint.status = ASTRA_JOINT_STATUS_TRACKED; joint.worldPosition = p[j];
        // A real camera fills this in itself. Here it is a placeholder so the
        // preview path gets exercised without hardware: a pinhole projection
        // picked only to keep the whole figure inside 640x480.
        const float focal = 500.f;
        joint.depthPosition = {ASTRA_TEMP_IMAGE_WIDTH * 0.5f + p[j].x * focal / p[j].z,
                               ASTRA_TEMP_IMAGE_HEIGHT * 0.5f - p[j].y * focal / p[j].z};
        joint.orientation.m00 = joint.orientation.m11 = joint.orientation.m22 = 1;
    }
    return list;
}
int number(const std::string& text) {
    size_t end = 0; int n = std::stoi(text, &end);
    if (end != text.size()) throw std::runtime_error("Invalid integer: " + text);
    return n;
}
}
int main(int argc, char** argv) {
    // stdout is a pipe when Unity launches this, and a pipe is fully buffered.
    // "[P1] bodies: 1" - the one line someone is waiting for - would stay in the
    // buffer until 4 KB accumulated. Flush every line instead.
    std::cout << std::unitbuf;
    std::cerr << std::unitbuf;
    try {
        bool simulated = false, dual = false; int port = 7001, frames = 0, warmup = 2, colorPort = 0, mirrorPort = 0, startDelay = 0;
        std::string host = "127.0.0.1", license, device = "device/default", label, logPath, dumpDepth;
        bool noRegistration = false, showModes = false;
        int wristDepthPort = 0;
        for (int i = 1; i < argc; ++i) {
            std::string option = argv[i];
            if (option == "--help") {
                std::cout << "AstraUnityBridge [--device device/sensorN] [--label NAME] [--simulate] [--warmup seconds]"
                             " [--host IPv4] [--port 7001] [--frames N] [--license FILE] [--color-port 7005]"
                             " [--mirror-port 7012] [--wrist-depth-port PORT] [--start-delay ms] [--log FILE] [--dump-depth FILE.pgm] [--list-modes] [--project-world] [--color-mode 320x240] [--depth-mode 320x240] [--color-hold ms] [--dual (legacy)]\n"; return 0;
            }
            if (option == "--simulate") { simulated = true; continue; }
            if (option == "--dual") { dual = true; continue; }
            if (option == "--list-modes") { showModes = true; continue; }
            if (option == "--project-world") { g_projectWorld = true; continue; }
            if (option == "--no-registration") { noRegistration = true; continue; }
            if (i + 1 >= argc) throw std::runtime_error("Missing value for " + option);
            std::string value = argv[++i];
            if (option == "--host") host = value;
            else if (option == "--port") port = number(value);
            else if (option == "--frames") frames = number(value);
            else if (option == "--warmup") warmup = number(value);
            else if (option == "--license") license = value;
            else if (option == "--color-port") colorPort = number(value);
            else if (option == "--mirror-port") mirrorPort = number(value);
            else if (option == "--wrist-depth-port") wristDepthPort = number(value);
            else if (option == "--device") device = value;
            else if (option == "--label") label = value;
            else if (option == "--start-delay") startDelay = number(value);
            else if (option == "--log") logPath = value;
            else if (option == "--dump-depth") dumpDepth = value;
            else if (option == "--color-mode") g_colorMode = parseMode(value);
            else if (option == "--depth-mode") g_depthMode = parseMode(value);
            else if (option == "--color-hold") g_colorHold = number(value);
            else throw std::runtime_error("Unknown option " + option);
        }
        if (!logPath.empty()) teeToFile(logPath);
        if (showModes) { listModes(license, device); return 0; }
        if (port < 1 || port > (dual ? 65534 : 65535) || frames < 0 || warmup < 0 || warmup > 60) throw std::runtime_error("Invalid port, frame count or warmup");
        if (startDelay < 0 || startDelay > 30000) throw std::runtime_error("--start-delay must be 0..30000 ms");
        if (colorPort && simulated) throw std::runtime_error("--color-port works with a live camera only");
        // In dual mode the second camera takes the next port, so the pair has to
        // fit: 7005/7006 by default.
        if (colorPort && dual && colorPort >= 65535) throw std::runtime_error("--color-port must leave room for the second camera");
        if (mirrorPort && (dual || simulated)) throw std::runtime_error("--mirror-port works with a single live camera only");
        if (mirrorPort && mirrorPort == port) throw std::runtime_error("--mirror-port must differ from --port");
        if (wristDepthPort && (dual || simulated || wristDepthPort < 1 || wristDepthPort == port || wristDepthPort == mirrorPort ||
            wristDepthPort > 65535)) throw std::runtime_error("Wrist depth needs a separate UDP port on a live single-device bridge");
        // One process per camera is the supported way to run two bodies: the
        // body tracker binds to a single device per process, so "--dual" can
        // open both stream sets and still report an empty body list on both.
        if (dual && device != "device/default") throw std::runtime_error("--device is for single-camera mode; drop --dual and run one process per camera");
        if (dual) std::cerr << "WARNING: --dual opens two cameras in one process. The body tracker binds to a single "
                               "device per process, so both feeds can report zero bodies. Prefer two processes with "
                               "--device device/sensor0 / --device device/sensor1.\n";
        SetConsoleCtrlHandler(stop, TRUE);
        // Ctrl+C and the console window's close button arrive through the
        // handler above. Neither exists when Unity starts this process with
        // CreateNoWindow and no console - and that is the case that used to end
        // in TerminateProcess, leaving the streamset open, the camera streaming
        // and the next run failing with "Failed to send a USB control request".
        // Unity closes the write end of the stdin pipe when it stops Play (or
        // crashes), so EOF there is a shutdown request that always arrives.
        if (!_isatty(_fileno(stdin))) {
            std::thread([] {
                char c;
                while (isRunning() && std::cin.get(c)) { if (c == 'q' || c == 'Q') break; }
                InterlockedExchange(&running, 0);
            }).detach();
        }
        // Two processes opening their cameras in the same instant fight over the
        // USB controller. The second one waits here and opens cleanly.
        if (startDelay > 0) {
            std::cout << "Starting in " << startDelay << " ms (staggered with the other camera)...\n";
            for (int waited = 0; waited < startDelay && isRunning(); waited += 100)
                std::this_thread::sleep_for(std::chrono::milliseconds(100));
        }
        // Two processes now share the console-less world, so every line says
        // which camera it belongs to. "--label P2" prefixes the output.
        auto prefix = [&]() { return label.empty() ? std::string() : "[" + label + "] "; };
        Socket socket; socket.open(host, port);
        Socket socket2; if (dual) socket2.open(host, port + 1);
        Socket mirror; if (mirrorPort) { mirror.open(host, mirrorPort); std::cout << "Body mirror -> " << host << ':' << mirrorPort << '\n'; }
        Sensor sensor, sensor2;
        // A dual session with one dead camera used to abort completely, so the
        // player in front of the healthy camera also lost tracking. Keep going
        // with camera 0 and say so loudly: P2 stays silent, P1 still fights.
        bool second = dual;
        if (!simulated) {
            // Name the camera in the log. When one of two identical devices
            // fails, "failed to open device ... \?\usb#vid_2bc5..." does not
            // tell anyone which physical camera to unplug.
            auto openCamera = [&](Sensor& target, const std::string& uri, bool initialize, const char* role) {
                // Five attempts, 1-1-2-2 s apart. Three attempts (4 s) was too
                // short: a camera the previous run left streaming can take six
                // seconds to come back, and the bridge gave up at four, exited 1
                // and took the preview window with it. The other common failure
                // is not timing at all - two cameras on one USB hub, where the
                // loser cannot send the control request that starts body
                // tracking, no matter how long it waits.
                const int attempts = 5;
                std::string lastError;
                for (int attempt = 1; attempt <= attempts; ++attempt) {
                    std::cout << prefix() << "Opening " << role << " (" << uri << ')'
                              << (attempt > 1 ? " - attempt " + std::to_string(attempt) + "/" + std::to_string(attempts) : "")
                              << "..." << std::endl;
                    try {
                        target.open(license, uri, initialize, colorPort != 0);
                        if (attempt > 1) std::cout << prefix() << role << " opened on attempt " << attempt << ".\n";
                        return;
                    } catch (const std::exception& error) {
                        lastError = error.what();
                        target.reset();
                        // After reset() the SDK is down, so the next attempt has
                        // to initialise it again even when this sensor was the
                        // second one of a legacy --dual pair.
                        initialize = true;
                        if (attempt < attempts) {
                            const int wait = attempt < 3 ? 1 : 2;
                            std::cerr << prefix() << "WARNING: " << role << " did not open: " << lastError << '\n'
                                      << prefix() << "WARNING: retrying in " << wait
                                      << "s - the camera may still be releasing USB from the previous run.\n";
                            std::this_thread::sleep_for(std::chrono::seconds(wait));
                        }
                    }
                }
                throw std::runtime_error(std::string(role) + " failed: " + lastError +
                                         " [if two cameras share one hub, move one to a rear port on the motherboard]");
            };
            openCamera(sensor, dual ? "device/sensor0" : device, true, dual ? "camera 0" : "camera");
            if (dual) {
                try { openCamera(sensor2, "device/sensor1", false, "camera 1"); }
                catch (const std::exception& error) {
                    second = false;
                    std::cerr << "WARNING: " << error.what() << '\n'
                              << "WARNING: continuing with camera 0 only, P2 receives no data.\n";
                }
            }
        }
        if (colorPort) {
            sensor.startColor();
            if (second) sensor2.startColor();
        }
        if (!simulated) {
            sensor.describe(prefix() + "camera");
            if (second) sensor2.describe(prefix() + "camera 2");
        }
        if (!dumpDepth.empty() && !simulated) {
            sensor.startDepth();
            if (second) sensor2.startDepth();
        }
        // The Astra SDK registers the depth stream into the colour camera's
        // frame by default. That is what made a single-camera preview line up
        // pixel for pixel: joint pixels, colour pixels and depth pixels were
        // one grid. With no colour stream started there is nothing to register
        // against, and the joints come out in a frame that matches neither the
        // raw depth nor the UVC picture. Turning it off restores the plain
        // depth grid, which is the only frame the preview can trust here.
        if (noRegistration && !simulated) {
            sensor.disableRegistration();
            if (second) sensor2.disableRegistration();
            sensor.describe(prefix() + "camera after");
            if (second) sensor2.describe(prefix() + "camera 2 after");
        }
        ColorFeed color;
        if (colorPort) {
            color.open(colorPort);
            std::cout << "COLOR RGB -> 127.0.0.1:" << colorPort << '\n';
        }
        // The second camera gets the next port. Both feeds only copy frames
        // while a viewer is attached, so a session without preview pays nothing
        // for them.
        ColorFeed color2;
        if (colorPort && second) {
            color2.open(colorPort + 1);
            std::cout << "COLOR RGB (second camera) -> 127.0.0.1:" << colorPort + 1 << '\n';
        }
        auto start = std::chrono::steady_clock::now();
        auto lastFrame = start;
        const std::string session = std::to_string(GetCurrentProcessId()) + "-" + std::to_string(
            std::chrono::system_clock::now().time_since_epoch().count());
        WristDepthSender wristDepth;
        if (wristDepthPort) {
            wristDepth.open(wristDepthPort, session);
            wristDepth.configure(sensor.sensor, sensor.depth);
        }
        std::cout << prefix() << (simulated ? "SIMULATED" : "LIVE ASTRA") << " -> " << host << ':' << port
                  << " (" << (simulated ? std::string("simulated") : device) << "). Ctrl+C stops.\n";
        if (dual) {
            std::cout << (second ? "Second camera -> " : "Second camera unavailable, single feed -> ")
                      << host << ':' << port + 1 << '\n';
            const int cameras = second ? 2 : 1;
            long long counts[2] = {0, 0};
            auto lastFrames = std::array<std::chrono::steady_clock::time_point, 2>{start, start};
            while (isRunning() && (!frames || counts[0] < frames || (second && counts[1] < frames))) {
                auto now = std::chrono::steady_clock::now();
                auto elapsed = std::chrono::duration_cast<std::chrono::milliseconds>(now - start).count();
                if (!simulated) check(astra_update(), "astra_update");
                for (int i = 0; i < cameras; ++i) {
                    if (frames && counts[i] >= frames) continue;
                    astra_body_list_t bodies{};
                    astra_frame_index_t index = static_cast<int>(counts[i]);
                    if (simulated) bodies = simulate(elapsed / 1000. + i * 0.5, warmup);
                    else {
                        astra_reader_frame_t frame = nullptr;
                        // A finite timeout, not 0: an endless wait inside here
                        // is what made Ctrl+C and the close button look dead,
                        // and the only way out was killing the process - the
                        // exact thing that left the camera streaming.
                        auto rc = astra_reader_open_frame(i == 0 ? sensor.reader : sensor2.reader, 100, &frame);
                        if (rc == ASTRA_STATUS_TIMEOUT) {
                            if (now - lastFrames[i] > std::chrono::seconds(10))
                                throw std::runtime_error("Camera sensor" + std::to_string(i) + " has no frames for 10 seconds. Check the camera, USB and license.");
                            continue;
                        }
                        check(rc, "reader_open_frame");
                        // Colour first: with two streams open a frame can carry
                        // colour only, and returning here before publishing would
                        // leave the preview stuck on the last body frame.
                        if (colorPort) {
                            astra_colorframe_t colorFrame = nullptr;
                            if (astra_frame_get_colorframe(frame, &colorFrame) == ASTRA_STATUS_SUCCESS) {
                                astra_image_metadata_t metadata{};
                                astra_rgb_pixel_t* pixels = nullptr;
                                uint32_t byteLength = 0;
                                astra_frame_index_t colorIndex = 0;
                                if (astra_colorframe_get_metadata(colorFrame, &metadata) == ASTRA_STATUS_SUCCESS &&
                                    astra_colorframe_get_data_rgb_ptr(colorFrame, &pixels, &byteLength) == ASTRA_STATUS_SUCCESS &&
                                    pixels != nullptr &&
                                    byteLength >= static_cast<uint32_t>(metadata.width) * metadata.height * 3) {
                                    astra_colorframe_get_frameindex(colorFrame, &colorIndex);
                                    (i == 0 ? color : color2).publish(
                                        reinterpret_cast<const uint8_t*>(pixels), metadata.width, metadata.height,
                                        static_cast<uint32_t>(colorIndex), static_cast<uint64_t>(elapsed));
                                }
                            }
                        }
                        astra_bodyframe_t bodyFrame = nullptr;
                        rc = astra_frame_get_bodyframe(frame, &bodyFrame);
                        if (rc == ASTRA_STATUS_SUCCESS) rc = astra_bodyframe_get_frameindex(bodyFrame, &index);
                        if (rc == ASTRA_STATUS_SUCCESS) rc = astra_bodyframe_body_list(bodyFrame, &bodies);
                        astra_reader_close_frame(&frame);
                        // With the colour stream running, a frame may carry colour only.
                        if (rc != ASTRA_STATUS_SUCCESS && !colorPort) check(rc, "read_body_frame");
                        if (rc != ASTRA_STATUS_SUCCESS) {
                            if (now - lastFrames[i] > std::chrono::seconds(10))
                                throw std::runtime_error("Camera sensor" + std::to_string(i) + " has no body frames for 10 seconds. Check the camera, USB and license.");
                            continue;
                        }
                        lastFrames[i] = now;
                    }
                    (i == 0 ? socket : socket2).send(packet(bodies, counts[i], index, session, elapsed, simulated));
                    ++counts[i];
                }
                if (simulated) std::this_thread::sleep_until(start + std::chrono::milliseconds(counts[0] * 1000 / 30));
                else std::this_thread::sleep_for(std::chrono::milliseconds(2));
            }
            std::cout << "Stopped. Camera frames: " << counts[0] << ", " << counts[1]
                      << ". Releasing the cameras..." << std::endl;
            return 0;
        }
        long long sequence = 0;
        int lastCount = -1;
        // A live camera never goes quiet for this long. Catching the stall fast
        // is what makes the reopen below feel like a hiccup instead of a rig
        // that stopped tracking until someone restarted it by hand.
        const auto StallTimeout = std::chrono::seconds(6);
        // Opening the camera's other USB interface (the UVC colour preview) can
        // reset the whole composite device, and the SDK session dies with it:
        // frames simply stop. Exiting left the preview running against a bridge
        // that was no longer there, and the only symptom was "no body". Reopen
        // instead, up to three times, and say so in the log.
        int recoveries = 0;
        auto reopen = [&]() -> bool {
            ++recoveries;
            if (recoveries > 3) return false;
            std::cerr << prefix() << "WARNING: no frames for 6 s, reopening the camera ("
                      << recoveries << "/3)...\n";
            sensor.reset();
            std::this_thread::sleep_for(std::chrono::milliseconds(400));
            try {
                sensor.open(license, device, true, colorPort != 0);
                if (colorPort) sensor.startColor();
                if (wristDepthPort) wristDepth.configure(sensor.sensor, sensor.depth);
            } catch (const std::exception& error) {
                std::cerr << prefix() << "WARNING: reopen failed: " << error.what() << '\n';
                return true;
            }
            lastFrame = std::chrono::steady_clock::now();
            std::cout << prefix() << "Camera reopened, resuming." << std::endl;
            return true;
        };
        bool colourHeld = false;
        while (isRunning() && (!frames || sequence < frames)) {
            auto now = std::chrono::steady_clock::now();
            auto elapsed = std::chrono::duration_cast<std::chrono::milliseconds>(now - start).count();
            // The colour stream exists only so the SDK can read this camera's
            // own depth-to-colour calibration; once that is in memory the extra
            // 7 MB/s buys nothing on a bus that is already full. --color-hold
            // stops it after N ms and leaves the picture to the UVC interface,
            // which is the only colour source that works on both cameras at
            // once.
            if (g_colorHold > 0 && colorPort && !colourHeld && elapsed > g_colorHold) {
                sensor.stopColor();
                colourHeld = true;
                std::cout << prefix() << "colour stream stopped after warm-up\n";
            }
            astra_body_list_t bodies{}; astra_frame_index_t index = static_cast<int>(sequence);
            if (simulated) bodies = simulate(elapsed / 1000., warmup);
            else {
                check(astra_update(), "astra_update");
                astra_reader_frame_t frame = nullptr;
                // See the dual branch: a 100 ms poll keeps Ctrl+C responsive
                // instead of blocking forever on a camera that stopped sending.
                auto rc = astra_reader_open_frame(sensor.reader, 100, &frame);
                if (rc == ASTRA_STATUS_TIMEOUT) {
                    if (now - lastFrame > StallTimeout) {
                        if (!reopen()) throw std::runtime_error("No body frames for 6 seconds, and reopening the camera did not help. Check camera, USB, and SDK license.");
                    }
                    std::this_thread::sleep_for(std::chrono::milliseconds(2)); continue;
                }
                check(rc, "reader_open_frame");
                // One frame, twenty in: long enough that the stream is running at
                // its real mode, early enough that it is still the same scene as
                // the colour frame the preview saves at startup.
                if (!dumpDepth.empty() && sequence == 20) {
                    astra_depthframe_t depthFrame = nullptr;
                    astra_image_metadata_t metadata{};
                    int16_t* pixels = nullptr;
                    uint32_t bytes = 0;
                    if (astra_frame_get_depthframe(frame, &depthFrame) == ASTRA_STATUS_SUCCESS &&
                        astra_depthframe_get_metadata(depthFrame, &metadata) == ASTRA_STATUS_SUCCESS &&
                        astra_depthframe_get_data_ptr(depthFrame, &pixels, &bytes) == ASTRA_STATUS_SUCCESS &&
                        pixels != nullptr &&
                        bytes >= static_cast<uint32_t>(metadata.width) * metadata.height * 2) {
                        if (writeDepthPgm(dumpDepth, reinterpret_cast<const uint16_t*>(pixels),
                                          metadata.width, metadata.height))
                            std::cout << prefix() << "Depth frame " << metadata.width << 'x' << metadata.height
                                      << " written to " << dumpDepth << '\n';
                    }
                }
                if (colorPort) {
                    astra_colorframe_t colorFrame = nullptr;
                    if (astra_frame_get_colorframe(frame, &colorFrame) == ASTRA_STATUS_SUCCESS) {
                        astra_image_metadata_t metadata{};
                        astra_rgb_pixel_t* pixels = nullptr;
                        uint32_t byteLength = 0;
                        astra_frame_index_t colorIndex = 0;
                        if (astra_colorframe_get_metadata(colorFrame, &metadata) == ASTRA_STATUS_SUCCESS &&
                            astra_colorframe_get_data_rgb_ptr(colorFrame, &pixels, &byteLength) == ASTRA_STATUS_SUCCESS &&
                            pixels != nullptr &&
                            byteLength >= static_cast<uint32_t>(metadata.width) * metadata.height * 3) {
                            astra_colorframe_get_frameindex(colorFrame, &colorIndex);
                            color.publish(reinterpret_cast<const uint8_t*>(pixels), metadata.width, metadata.height,
                                          static_cast<uint32_t>(colorIndex), static_cast<uint64_t>(elapsed));
                        }
                    }
                }
                astra_bodyframe_t bodyFrame = nullptr;
                rc = astra_frame_get_bodyframe(frame, &bodyFrame);
                if (rc == ASTRA_STATUS_SUCCESS) rc = astra_bodyframe_get_frameindex(bodyFrame, &index);
                if (rc == ASTRA_STATUS_SUCCESS) rc = astra_bodyframe_body_list(bodyFrame, &bodies);
                if (rc == ASTRA_STATUS_SUCCESS && wristDepthPort) wristDepth.publish(frame, bodyFrame);
                astra_reader_close_frame(&frame);
                // With the colour stream running, a frame may carry colour only.
                if (rc != ASTRA_STATUS_SUCCESS && !colorPort && !wristDepthPort) check(rc, "read_body_frame");
                if (rc != ASTRA_STATUS_SUCCESS) {
                    if (now - lastFrame > StallTimeout) {
                        if (!reopen()) throw std::runtime_error("No body frames for 6 seconds, and reopening the camera did not help. Check camera, USB, and SDK license.");
                    }
                    continue;
                }
                lastFrame = now;
            }
            const std::string json = packet(bodies, sequence, index, session, elapsed, simulated);
            socket.send(json);
            if (mirrorPort) mirror.send(json);
            // Print when the body count changes, not only every 5 seconds: a
            // body appearing or disappearing is the one event worth seeing in
            // a console, and "$frame, bodies: 0" forever told nobody whether
            // the camera was blind or the person had just walked away.
            if (sequence % 150 == 0 || bodies.count != lastCount)
                std::cout << prefix() << "Frame " << sequence << ", bodies: " << bodies.count << '\n';
            lastCount = bodies.count;
            ++sequence;
            if (simulated) std::this_thread::sleep_until(start + std::chrono::milliseconds(sequence * 1000 / 30));
        }
        std::cout << prefix() << "Stopped after " << sequence << " frames. Releasing the camera..." << std::endl;
        return 0;
    } catch (const std::exception& e) { std::cerr << "ERROR: " << e.what() << '\n'; return 1; }
}
