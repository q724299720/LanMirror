package local.lanmirror

import org.junit.Assert.*
import org.junit.Test

class GestureMappingTest {
    @Test fun squareCanvasMapsLandscapeAndIgnoresItsPadding() {
        val point = mapVideoPoint(.1, .3186666667, 1280, 1280, 2400, 1088)!!
        assertEquals(240f, point.first, .01f)
        assertEquals(108.8f, point.second, .01f)
        assertNull(mapVideoPoint(.5, .1, 1280, 1280, 2400, 1088))
    }
    @Test fun squareCanvasMapsPortraitAndIgnoresItsPadding() {
        val point = mapVideoPoint(.3186666667, .1, 1280, 1280, 1088, 2400)!!
        assertEquals(108.8f, point.first, .01f)
        assertEquals(240f, point.second, .01f)
        assertNull(mapVideoPoint(.1, .5, 1280, 1280, 1088, 2400))
    }
    @Test fun portraitCenterMapsToScreenCenter() {
        val point = mapVideoPoint(.5, .5, 576, 1280, 1088, 2400)!!
        assertEquals(544f, point.first, .01f); assertEquals(1200f, point.second, .01f)
    }
    @Test fun landscapeLetterboxingIsRemoved() {
        val center = mapVideoPoint(.5, .5, 576, 1280, 2400, 1088)!!
        assertEquals(1200f, center.first, .01f); assertEquals(544f, center.second, .01f)
        assertNull(mapVideoPoint(.5, .1, 576, 1280, 2400, 1088))
        assertNull(mapVideoPoint(.5, .9, 576, 1280, 2400, 1088))
    }
    @Test fun rejectsOutsideAndNonFiniteCoordinates() {
        assertNull(mapVideoPoint(-.1, .5, 576, 1280, 1088, 2400))
        assertNull(mapVideoPoint(Double.NaN, .5, 576, 1280, 1088, 2400))
        assertNull(mapVideoPoint(.5, .5, 0, 1280, 1088, 2400))
    }
}
