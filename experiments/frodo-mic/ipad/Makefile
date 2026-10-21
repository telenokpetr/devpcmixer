ARCHS = armv7
TARGET = iphone:clang:9.3:9.0

include $(THEOS)/makefiles/common.mk
APPLICATION_NAME = FrodoMicTest
FrodoMicTest_FILES = main.m FMAppDelegate.m FMViewController.m
FrodoMicTest_FRAMEWORKS = UIKit AVFoundation AudioToolbox QuartzCore
FrodoMicTest_CFLAGS = -fobjc-arc
include $(THEOS_MAKE_PATH)/application.mk
