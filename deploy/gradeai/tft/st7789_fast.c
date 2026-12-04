/* SPI mode 0 on GradeAI's Raspberry Pi 3B+ wiring.
 * lgpio owns and configures the lines. Only the two claimed data/clock
 * outputs are written here; chip select, D/C and reset stay with lgpio.
 */
#define _POSIX_C_SOURCE 200809L
#include <fcntl.h>
#include <stddef.h>
#include <stdint.h>
#include <sys/mman.h>
#include <time.h>
#include <unistd.h>

enum {
    GPIO_MAP_SIZE = 4096,
    GPSET0 = 0x1c / 4,
    GPCLR0 = 0x28 / 4,
    GPLEV0 = 0x34 / 4,
    MOSI = 1u << 20,
    CLOCK = 1u << 10,
    MIN_PHASE_NS = 160,
};

void *gradeai_tft_gpio_open(void)
{
    int fd = open("/dev/gpiomem", O_RDWR | O_CLOEXEC | O_SYNC);
    if (fd < 0)
        return NULL;
    void *address = mmap(NULL, GPIO_MAP_SIZE, PROT_READ | PROT_WRITE, MAP_SHARED, fd, 0);
    close(fd);
    return address == MAP_FAILED ? NULL : address;
}

void gradeai_tft_gpio_close(void *address)
{
    munmap(address, GPIO_MAP_SIZE);
}

static inline void hold_phase(volatile uint32_t *gpio)
{
    struct timespec start, now;
    /* Read back from the peripheral before timing the edge. */
    (void)gpio[GPLEV0];
    clock_gettime(CLOCK_MONOTONIC, &start);
    do {
        clock_gettime(CLOCK_MONOTONIC, &now);
    } while ((int64_t)(now.tv_sec - start.tv_sec) * 1000000000LL
             + now.tv_nsec - start.tv_nsec < MIN_PHASE_NS);
}

void gradeai_tft_gpio_send(void *address, const uint8_t *data, size_t count)
{
    volatile uint32_t *gpio = address;
    gpio[GPCLR0] = CLOCK;
    for (size_t i = 0; i < count; ++i) {
        for (unsigned int bit = 0x80; bit; bit >>= 1) {
            gpio[(data[i] & bit) ? GPSET0 : GPCLR0] = MOSI;
            hold_phase(gpio);
            gpio[GPSET0] = CLOCK;
            hold_phase(gpio);
            gpio[GPCLR0] = CLOCK;
        }
    }
    (void)gpio[GPLEV0];
}
