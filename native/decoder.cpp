#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstdint>
#include <memory>
extern "C"
{
#include <libavcodec/avcodec.h>
#include <libavformat/avformat.h>
#include <libswscale/swscale.h>
}
#define API extern "C" __declspec(dllexport)
using Clock = std::chrono::steady_clock;
struct Reader
{
    AVFormatContext *file = avformat_alloc_context();
    AVCodecContext *codec = nullptr;
    AVPacket *packet = av_packet_alloc();
    AVFrame *frame = av_frame_alloc();
    SwsContext *scale = nullptr;
    AVStream *stream = nullptr;
    int index = -1;
    int64_t origin = 0, last = -1;
    bool eof = false;
    Clock::time_point expires;
    ~Reader()
    {
        sws_freeContext(scale);
        avcodec_free_context(&codec);
        av_packet_free(&packet);
        av_frame_free(&frame);
        avformat_close_input(&file);
    }
    static int interrupt(void *arg) noexcept
    {
        return Clock::now() >= static_cast<Reader *>(arg)->expires;
    }
    bool open(const char *path)
    {
        if (!file || !packet || !frame)
            return false;
        expires = Clock::now() + std::chrono::seconds(4);
        file->interrupt_callback = {interrupt, this};
        if (avformat_open_input(&file, path, av_find_input_format("mov"), nullptr) < 0 ||
            avformat_find_stream_info(file, nullptr) < 0)
            return false;
        const AVCodec *decoder = nullptr;
        index = av_find_best_stream(file, AVMEDIA_TYPE_VIDEO, -1, -1, &decoder, 0);
        if (index < 0 || !decoder)
            return false;
        stream = file->streams[index];
        if (stream->start_time != AV_NOPTS_VALUE)
            origin = stream->start_time;
        codec = avcodec_alloc_context3(decoder);
        if (!codec || avcodec_parameters_to_context(codec, stream->codecpar) < 0)
            return false;
        codec->thread_count = 2;
        codec->max_pixels = 4096LL * 2304;
        return avcodec_open2(codec, decoder, nullptr) >= 0;
    }
    bool next()
    {
        while (!interrupt(this))
        {
            const int r = avcodec_receive_frame(codec, frame);
            if (r == 0)
                return true;
            if (r != AVERROR(EAGAIN) || eof)
                return false;
            while (true)
            {
                av_packet_unref(packet);
                if (interrupt(this))
                    return false;
                int rc = av_read_frame(file, packet);
                if (rc == AVERROR_EOF)
                {
                    eof = true;
                    if (avcodec_send_packet(codec, nullptr) < 0)
                        return false;
                    break;
                }
                if (rc < 0)
                    return false;
                if (packet->stream_index != index)
                    continue;
                rc = avcodec_send_packet(codec, packet);
                av_packet_unref(packet);
                if (rc < 0)
                    return false;
                break;
            }
        }
        return false;
    }
    int read(int64_t target, uint8_t *dst, int w, int h, int64_t *pts)
    {
        expires = Clock::now() + std::chrono::seconds(3);
        const AVRational ms{1, 1000};
        if (target < 0 || target > INT64_C(31536000000))
            return -1;
        if (stream->duration != AV_NOPTS_VALUE && target >= av_rescale_q(stream->duration, stream->time_base, ms))
            return 0;
        if (last < 0 || target < last || target - last > 500)
        {
            int64_t ts = av_rescale_q(target, ms, stream->time_base);
            if (ts > 0 && origin > INT64_MAX - ts)
                return -1;
            if (av_seek_frame(file, index, origin + ts, AVSEEK_FLAG_BACKWARD) < 0)
                return 0;
            avcodec_flush_buffers(codec);
            av_frame_unref(frame);
            eof = false;
            last = -1;
        }
        while (last < target)
        {
            if (!next())
                return 0;
            int64_t stamp = frame->best_effort_timestamp;
            if (stamp == AV_NOPTS_VALUE || stamp < origin)
                continue;
            if (origin < 0 && stamp > INT64_MAX + origin)
                return -1;
            last = av_rescale_q(stamp - origin, stream->time_base, ms);
        }
        if (!frame->data[0] || frame->width <= 0 || frame->height <= 0 || frame->width > 4096 || frame->height > 4096)
            return -1;
        scale = sws_getCachedContext(scale, frame->width, frame->height, static_cast<AVPixelFormat>(frame->format), w,
                                     h, AV_PIX_FMT_BGRA, SWS_BILINEAR, nullptr, nullptr, nullptr);
        if (!scale)
            return -1;
        uint8_t *planes[] = {dst, nullptr, nullptr, nullptr};
        const int pitch[] = {w * 4, 0, 0, 0};
        *pts = last;
        return sws_scale(scale, frame->data, frame->linesize, 0, frame->height, planes, pitch) == h ? 1 : -1;
    }
};
API Reader *vd_open(const char *path) noexcept
{
    try
    {
        if (!path || !*path)
            return nullptr;
        auto r = std::make_unique<Reader>();
        return r->open(path) ? r.release() : nullptr;
    }
    catch (...)
    {
        return nullptr;
    }
}
API void vd_close(Reader *r) noexcept
{
    delete r;
}
API int vd_frame(Reader *r, int64_t target, uint8_t *dst, int capacity, int w, int h, int64_t *pts) noexcept
{
    if (!r || !dst || !pts || w < 1 || h < 1 || w > 4096 || h > 4096 || capacity < int64_t(w) * h * 4)
        return -1;
    try
    {
        return r->read(target, dst, w, h, pts);
    }
    catch (...)
    {
        return -1;
    }
}
